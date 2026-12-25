// The progress bar of the first-run console window: a percentage with a bar, so the several-minute first setup is
// understandable. LaunchProgress.Percent is a pure function (phase + the game server's log markers + the time spent in
// the current step -> percent); LaunchProgressReporter draws it (redrawn in place on a console, one line per 10% when
// the output is redirected to a file or runs without a terminal).

using System.Globalization;

/// <summary>Where the launcher is: not launching (or a stop was asked), starting, ready, or failed.</summary>
internal enum StartupStage
{
    /// <summary>Not launching: plain bridge mode, or the game was stopped on purpose. Nothing to wait for.</summary>
    Idle,

    /// <summary>The database and game server are coming up.</summary>
    Starting,

    /// <summary>HNMO is ready.</summary>
    Ready,

    /// <summary>The start failed.</summary>
    Failed,
}

/// <summary>What the launcher knows right now, read together.</summary>
/// <param name="Stage">Where it is.</param>
/// <param name="Percent">0 to 100.</param>
/// <param name="Phase">The step.</param>
/// <param name="Text">The step in English.</param>
/// <param name="Elapsed">Time since the start began.</param>
/// <param name="FirstRun">True when the owner's first-time setup has not been done yet.</param>
/// <param name="Error">Why the start failed (null otherwise).</param>
internal sealed record StartupSnapshot(StartupStage Stage, int Percent, LaunchPhase Phase, string Text, TimeSpan Elapsed, bool FirstRun, string? Error);

/// <summary>The steps of the start, in order.</summary>
internal enum LaunchPhase
{
    /// <summary>Checking ports and a server left from an earlier start (0-5%).</summary>
    Preparing,

    /// <summary>initdb: creating the save game database (5-20%).</summary>
    CreatingDatabase,

    /// <summary>pg_ctl start (20-25%).</summary>
    StartingDatabase,

    /// <summary>The game server's own start-up (25-95%), refined by <see cref="ServerMarker"/>.</summary>
    StartingServer,

    /// <summary>The Season 6.3 data gets its own database, only once (35-95%).</summary>
    MovingData,

    /// <summary>The connect server answers; the other programs and ports come up (95-99%).</summary>
    WaitingPorts,

    /// <summary>HNMO is ready (100%).</summary>
    Ready,
}

/// <summary>What the game server's log has said so far (the furthest marker seen).</summary>
internal enum ServerMarker
{
    /// <summary>Nothing yet: the process was just started.</summary>
    None,

    /// <summary>"Creating host...".</summary>
    CreatingHost,

    /// <summary>"Host created".</summary>
    HostCreated,

    /// <summary>"The database is getting (re-)initialized..." (the long step of the first start).</summary>
    DatabaseInit,

    /// <summary>"...initialization finished.".</summary>
    DatabaseInitDone,

    /// <summary>"Starting host...".</summary>
    StartingHost,

    /// <summary>"Host started".</summary>
    HostStarted,

    /// <summary>"Game Server N - [...] initialized".</summary>
    GameServerInitialized,
}

internal static class LaunchProgress
{
    /// <summary>Where the move of the Season 6.3 data begins; the server's start-up before it ends there.</summary>
    internal const int MoveFloor = 35;

    // A step: where it starts, the bound it never reaches (the next step's start) and how fast it creeps towards it (seconds).
    private readonly record struct Segment(double Floor, double Ceiling, double Tau);

    // The order of the real server log (checked on a first start): Creating host, Host created, the database
    // initialization (the long step), Starting host, Host started, Game Server N initialized.
    private static readonly Dictionary<ServerMarker, Segment> FirstStart = new()
    {
        [ServerMarker.None] = new(25, 30, 8),
        [ServerMarker.CreatingHost] = new(30, 33, 3),
        [ServerMarker.HostCreated] = new(33, 35, 3),
        [ServerMarker.DatabaseInit] = new(35, 80, 150), // ~3.5 minutes on the owner's PC
        [ServerMarker.DatabaseInitDone] = new(80, 87, 10),
        [ServerMarker.StartingHost] = new(87, 92, 30),
        [ServerMarker.HostStarted] = new(92, 94, 20),
        [ServerMarker.GameServerInitialized] = new(94, 95, 10),
    };

    // Later starts have no database initialization: the host creation and start carry the bar.
    private static readonly Dictionary<ServerMarker, Segment> LaterStart = new()
    {
        [ServerMarker.None] = new(25, 30, 5),
        [ServerMarker.CreatingHost] = new(30, 45, 8),
        [ServerMarker.HostCreated] = new(45, 65, 12),
        [ServerMarker.DatabaseInit] = new(65, 80, 150),
        [ServerMarker.DatabaseInitDone] = new(80, 87, 10),
        [ServerMarker.StartingHost] = new(65, 85, 20),
        [ServerMarker.HostStarted] = new(85, 93, 15),
        [ServerMarker.GameServerInitialized] = new(93, 95, 10),
    };

    /// <summary>
    /// Maps the step, the furthest log marker and the seconds spent since the step (or marker) began to a percentage.
    /// Jumps to a step's start when it begins; between steps it creeps towards the next bound and never reaches it.
    /// </summary>
    /// <param name="phase">The step.</param>
    /// <param name="marker">The furthest game server log marker seen (only used in <see cref="LaunchPhase.StartingServer"/>).</param>
    /// <param name="firstStart">True when the save game database is created now (the first start).</param>
    /// <param name="segmentSeconds">Seconds since the phase began, or since the marker was seen.</param>
    /// <returns>0 to 100.</returns>
    public static int Percent(LaunchPhase phase, ServerMarker marker, bool firstStart, double segmentSeconds)
    {
        var segment = phase switch
        {
            LaunchPhase.Preparing => new Segment(0, 5, 3),
            LaunchPhase.CreatingDatabase => new Segment(5, 20, 45),
            LaunchPhase.StartingDatabase => new Segment(20, 25, 4),
            LaunchPhase.StartingServer => (firstStart ? FirstStart : LaterStart)[marker],
            LaunchPhase.MovingData => new Segment(MoveFloor, MoveFloor + 1, 1),
            LaunchPhase.WaitingPorts => new Segment(95, 99, 5),
            _ => new Segment(100, 100, 1),
        };
        if (phase == LaunchPhase.Ready)
        {
            return 100;
        }

        var seconds = Math.Max(0, segmentSeconds);
        var value = segment.Floor + ((segment.Ceiling - segment.Floor) * (1 - Math.Exp(-seconds / segment.Tau)));
        // Never reaches the next step's start (a step's integer part stays below its ceiling).
        return (int)Math.Min(Math.Floor(value), segment.Ceiling - 1);
    }

    /// <summary>Finds the marker a game server log line stands for, or null.</summary>
    /// <param name="line">One line of the server's output.</param>
    /// <returns>The marker, or null for any other line.</returns>
    public static ServerMarker? MarkerFromLine(string line)
    {
        if (line.Contains("Creating host", StringComparison.Ordinal))
        {
            return ServerMarker.CreatingHost;
        }

        if (line.Contains("is getting (re-)initialized", StringComparison.Ordinal))
        {
            return ServerMarker.DatabaseInit;
        }

        if (line.Contains("...initialization finished.", StringComparison.Ordinal))
        {
            return ServerMarker.DatabaseInitDone;
        }

        if (line.Contains("Host created", StringComparison.Ordinal))
        {
            return ServerMarker.HostCreated;
        }

        if (line.Contains("Starting host", StringComparison.Ordinal))
        {
            return ServerMarker.StartingHost;
        }

        if (line.Contains("Host started", StringComparison.Ordinal))
        {
            return ServerMarker.HostStarted;
        }

        if (line.Contains("Game Server ", StringComparison.Ordinal) && line.Contains(" initialized", StringComparison.Ordinal))
        {
            return ServerMarker.GameServerInitialized;
        }

        return null;
    }

    /// <summary>The bar line: <c>[##########----------]  52%  text</c>.</summary>
    /// <param name="percent">0 to 100.</param>
    /// <param name="text">What is going on.</param>
    /// <param name="barWidth">Characters inside the brackets.</param>
    /// <returns>The line, without a line break.</returns>
    public static string FormatBar(int percent, string text, int barWidth = 20)
    {
        percent = Math.Clamp(percent, 0, 100);
        var filled = percent * barWidth / 100;
        return string.Create(CultureInfo.InvariantCulture, $"[{new string('#', filled)}{new string('-', barWidth - filled)}] {percent,3}%  {text}");
    }
}

/// <summary>
/// Draws the bar. On a console (interactive) the line is redrawn in place with a carriage return; when the output is
/// redirected (the background mode's save/logs/console.log, a pipe) it writes plain lines, one per 10% and per step.
/// </summary>
internal sealed class LaunchProgressReporter : IDisposable
{
    private readonly object _gate = new();
    private readonly TextWriter _output;
    private readonly bool _interactive;
    private readonly Func<DateTime> _now;
    private readonly Action<string>? _record;
    private readonly Func<int> _width;
    private readonly Timer? _timer;
    private LaunchPhase _phase = LaunchPhase.Preparing;
    private ServerMarker _marker;
    private DateTime _segmentStart;
    private DateTime _begin;
    private bool _firstStart;
    private bool _expectedFirstStart;
    private int _percent;
    private string _text = "Preparing";
    private int _lastBucket = -1;
    private string? _lastPhaseKey;
    private bool _drawn;
    private bool _expectsMove;
    private double _moved;
    private bool _finished;

    public LaunchProgressReporter(TextWriter output, bool interactive, Func<DateTime>? now = null, Action<string>? record = null, Func<int>? width = null, bool timer = true)
    {
        this._output = output;
        this._interactive = interactive;
        this._now = now ?? (() => DateTime.UtcNow);
        this._record = record;
        this._width = width ?? ConsoleWidth;
        this._begin = this._segmentStart = this._now();
        if (timer)
        {
            this._timer = new Timer(_ => this.Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    public int Percent
    {
        get
        {
            lock (this._gate)
            {
                return this._percent;
            }
        }
    }

    /// <summary>Whether the game's first start (the save game is created now) is expected: changes the time estimates and the text.</summary>
    /// <param name="firstStart">True for the first start.</param>
    public void Begin(bool firstStart)
    {
        lock (this._gate)
        {
            this._firstStart = this._expectedFirstStart = firstStart;
            this._begin = this._segmentStart = this._now();
            this.Render();
        }
    }

    public void SetPhase(LaunchPhase phase, string text)
    {
        lock (this._gate)
        {
            if (phase < this._phase || this._finished)
            {
                return;
            }

            this._phase = phase;
            this._text = text;
            this._marker = ServerMarker.None;
            this._segmentStart = this._now();
            this.Render();
        }
    }

    /// <summary>The Season 6.3 data is moved at this start: the steps before it get less of the bar.</summary>
    public void ExpectMove()
    {
        lock (this._gate)
        {
            this._expectsMove = true;
        }
    }

    /// <summary>Shows how far the move of the Season 6.3 data is.</summary>
    /// <param name="fraction">0 to 1.</param>
    /// <param name="text">What is going on.</param>
    public void SetMove(double fraction, string text)
    {
        lock (this._gate)
        {
            if (this._phase > LaunchPhase.MovingData || this._finished)
            {
                return;
            }

            if (this._phase != LaunchPhase.MovingData)
            {
                this._phase = LaunchPhase.MovingData;
                this._segmentStart = this._now();
            }

            this._moved = Math.Clamp(fraction, 0, 1);
            this._text = text;
            this.Render();
        }
    }

    /// <summary>Reads one line of the game server's output: a log marker moves the bar.</summary>
    /// <param name="line">The line.</param>
    public void ObserveServerLine(string line)
    {
        var marker = LaunchProgress.MarkerFromLine(line);
        if (marker is not { } found)
        {
            return;
        }

        lock (this._gate)
        {
            if (this._phase != LaunchPhase.StartingServer || found <= this._marker || this._finished)
            {
                return;
            }

            this._marker = found;
            this._segmentStart = this._now();
            if (found >= ServerMarker.DatabaseInit)
            {
                this._firstStart = true; // a database is built now, whatever was expected
            }

            this.Render();
        }
    }

    /// <summary>The state the "HNMO is starting" page shows: the percentage, the step and what is going on.</summary>
    /// <returns>The values, read together.</returns>
    public (int Percent, LaunchPhase Phase, string Text) Snapshot()
    {
        lock (this._gate)
        {
            return (this._percent, this._phase, this._text);
        }
    }

    public void Tick()
    {
        lock (this._gate)
        {
            if (!this._finished)
            {
                this.Render();
            }
        }
    }

    /// <summary>Writes a line without breaking the bar (cleared, the line, the bar again).</summary>
    /// <param name="line">The text.</param>
    public void Note(string line)
    {
        lock (this._gate)
        {
            this.ClearBar();
            this._output.WriteLine(line);
            this._output.Flush();
            if (this._interactive && !this._finished && this._lastBucket >= 0)
            {
                this.Draw();
            }
        }
    }

    /// <summary>The start is over: 100% and the line is finished.</summary>
    /// <param name="text">The last text.</param>
    public void Complete(string text)
    {
        lock (this._gate)
        {
            if (this._finished)
            {
                return;
            }

            this._phase = LaunchPhase.Ready;
            this._text = text;
            this._percent = 100;
            this.Emit(force: true);
            this.Finish();
        }
    }

    /// <summary>The start failed or was stopped: the bar's line is ended where it stands.</summary>
    public void Abort()
    {
        lock (this._gate)
        {
            this.Finish();
        }
    }

    public void Dispose()
    {
        this._timer?.Dispose();
        this.Abort();
    }

    private static int ConsoleWidth()
    {
        try
        {
            // A console that doesn't report its size (0, as in some terminals' pseudo-consoles): a wide line.
            var width = Console.WindowWidth;
            return width < 40 ? 100 : width;
        }
        catch (IOException)
        {
            return 100;
        }
    }

    private void Finish()
    {
        if (this._finished)
        {
            return;
        }

        this._finished = true;
        if (this._interactive && this._drawn)
        {
            this._output.WriteLine();
            this._output.Flush();
        }

        this._drawn = false;
    }

    private void Render()
    {
        var seconds = (this._now() - this._segmentStart).TotalSeconds;
        // The bar never goes back: a marker from the other table (or a late phase) can only move it on.
        var percent = LaunchProgress.Percent(this._phase, this._marker, this._firstStart, seconds);
        if (this._phase == LaunchPhase.MovingData)
        {
            percent = LaunchProgress.MoveFloor + (int)((94 - LaunchProgress.MoveFloor) * this._moved);
        }
        else if (this._expectsMove && this._phase == LaunchPhase.StartingServer)
        {
            percent = 25 + ((percent - 25) * (LaunchProgress.MoveFloor - 25) / 70);
        }

        this._percent = Math.Max(this._percent, percent);
        this.Emit(force: false);
    }

    private string Text()
    {
        if (this._phase != LaunchPhase.StartingServer)
        {
            return this._text;
        }

        var spent = this._now() - this._begin;
        var clock = $"{(int)spent.TotalMinutes}:{spent.Seconds:00}";
        return this._expectedFirstStart
            ? $"{this._text} (first start, about 5 min; {clock} so far)"
            : $"{this._text} ({clock} so far)";
    }

    private void Emit(bool force)
    {
        var bucket = this._percent / 10;
        var phaseKey = $"{this._phase}";
        var text = this.Text();
        if (this._interactive)
        {
            this.Draw();
            this._lastBucket = bucket;
            this._lastPhaseKey = phaseKey;
            return;
        }

        // Plain: one line per 10% and per step, never a carriage return.
        if (force || bucket > this._lastBucket || phaseKey != this._lastPhaseKey)
        {
            var line = LaunchProgress.FormatBar(this._percent, text);
            this._output.WriteLine(line);
            this._output.Flush();
            this._lastBucket = bucket;
            this._lastPhaseKey = phaseKey;
            this._record?.Invoke(line);
            return;
        }
    }

    private void Draw()
    {
        var line = LaunchProgress.FormatBar(this._percent, this.Text());
        var width = Math.Max(30, this._width() - 1);
        if (line.Length > width)
        {
            line = line[..width];
        }

        this._output.Write("\r" + line.PadRight(width));
        this._output.Flush();
        this._drawn = true;
        if (this._lastPhaseKey != $"{this._phase}" || this._percent / 10 > this._lastBucket)
        {
            this._record?.Invoke(line.TrimEnd());
        }
    }

    private void ClearBar()
    {
        if (this._interactive && this._drawn)
        {
            var width = Math.Max(30, this._width() - 1);
            this._output.Write("\r" + new string(' ', width) + "\r");
            this._drawn = false;
        }
    }
}

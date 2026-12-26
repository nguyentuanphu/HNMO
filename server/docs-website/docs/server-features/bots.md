---
title: Server-side AI bots
sidebar_label: Bots
sidebar_position: 1
description: Persistent, autonomous characters which populate a server like real players.
---

# Server-side AI bots

Bots are persistent, autonomous characters which populate a server like real
players: they hunt with the skills of their class, level up, spend their points,
keep their buffs up, pick up and wear better gear, restock in town, group up,
defend themselves, and come and go over the day. A player who meets one should
not be able to tell it apart from a quiet human player.

They are driven entirely by the server. No game client is involved and no
packets are exchanged: a bot is a connection-less `OfflinePlayer` — the same
class which keeps a character playing after its owner logs out — with a
navigator on top which gives it a life of its own.

The feature is disabled by default. Enabling it is always a deliberate act of
the server admin.

## How it works

**Bots are ordinary accounts.** Each one is a regular `Account` with the `IsBot`
flag, holding up to five characters with generated names, levels, classes,
stats, skills and starter gear. They are created once, saved like any other
character, and reloaded on every start — a bot's progress belongs to the
server's data, not to a process. Every bot animates one character in its own
persistence context, so the characters of one account can play at the same time.
Names mix the styles players pick — fantasy names, compound names like
"DarkBlade", short handles like "xRavenx" and Vietnamese names like
"Minhtuan" — so the bots don't stand out as
one family. Names which look nearly the same, like "Hex" and "Hexx" or "Brodan"
and "Broaedan", are drawn again: they would read like one player's alts.

**Two ticks make up the mind of a bot.** The offline MU Helper AI runs twice a
second and does what it does for a human's offline session: attack, heal, buff,
pick items up. On top of it, a bot navigator runs twice a second as well and
decides the things an offline session never had to: where to hunt, when to travel
or warp, when to go shopping, whom to follow. A bot travels in short hops, so it
can stop for a monster on the way; the navigator starts the next hop as soon as
one ends. Everything a bot changes about itself —
equipping, jewels, resets, master points — is queued into the AI tick, so it
never runs while the combat handler is working on the same character.

**Bots act through the regular player actions.** Moving an item, talking to a
merchant, consuming a jewel, taking a warp: a bot goes through the same
actions with the same validations a client's packet would trigger. It cannot do
anything a player could not do, and rule changes apply to bots for free.

**The population is split over the game servers.** Bots count towards the player
count of their server exactly like players do, and a server which reached its
maximum player count turns new clients away — so a population large enough to
fill a server would lock the players out of it. `Bot capacity %` (60 by default)
is the share of a server's player limit its bots may occupy; the rest stays
reserved for the players. Which accounts a server animates is a pure function of
the account index and the set of configured game servers, so every server
computes the same split without asking the others — which also holds when each
game server runs as its own process. Exactly one server generates the
population, so accounts and character names are never created twice. Accounts
which do not fit stay offline until the deployment offers the room for them.

## Configuration

The *Bots* feature plugin, in the "Feature Plugins" section of the
[Plugins page](../admin-panel/plugins.md) of the admin panel:

- **`Enabled`** — spawns the bots after the server has started. Off by default.
- **`Number of accounts`** — how many bot accounts to maintain.
  A host who hasn't linked an HNMO account can have up to 10 bots online; accounts
  beyond that are kept and wait.
- **`Characters per account`** — how many characters each account animates at
  once (at most five).
- **`Bot capacity %`** — the share of a game server's maximum player count its
  bots may occupy; the rest is reserved for the players.
- **`Presence rotation`** — bots log in and out over the day instead of all
  being online around the clock.
- **`Min. online share %`** — how much of the population stays online at the
  quietest hour.
- **`Bots pay reset costs`** — whether bots pay the configured zen and item
  costs for their resets. Off by default: they take no part in the economy those
  costs are balanced for.
- **`Start as fresh characters`** — newly generated bots start like freshly
  created player characters: at level 1 with level-0 starter equipment, no reset
  history and only the skills their level-1 stats allow, instead of with a
  random level and upgraded gear. Only affects bots which are generated from now
  on - an existing population keeps its state until it is regenerated (see
  `Reset bots`).
- **`Jewel stock per kind`** — how many Jewels of Bless, Soul, Life and Chaos a
  bot keeps of each kind (Chaos only with a lucky piece to mix). Above it, it
  stops picking them up and sells what it already carries. Depends on the
  server's drop rates: on high rates a small stock keeps the backpack free, on
  low rates a larger one is never reached anyway.
- **`Maps forbidden for bots`** — maps bots never warp to, picked from the
  configured maps: they don't hunt there and don't follow a party leader there, and a bot which logs in on one leaves it.
  Players are not affected. Empty by default; servers use it for maps where bots
  get in the players' way, like the Arena or Crywolf.
- **`Potion stock charges`** — how many charges of healing and of mana potions a
  bot restocks to at a merchant. Depends on what the shops sell: a server whose
  potions come in stacks of 255 fills the target in a single purchase.
- **`Reset bots`** — deletes the whole population and generates it again, then
  clears itself. With the number of accounts set to zero it deletes without
  generating anything.
- **`Purge bots`** — deletes the whole population WITHOUT generating a new one,
  and switches the feature off. It works with the feature enabled or disabled;
  the switch-off is what makes it a purge, since the same pass would otherwise
  create the population again right after deleting it. Clears itself afterwards.

## What a bot does

### Hunting and travelling

A bot hunts where the monsters actually are: it scans its surroundings for live
monsters instead of walking to a spawn point which may be empty. Long distances
are covered with a cached route over the whole map, walked a few steps at a
time, so the bot can stop and fight on the way.

It only engages what it can survive. The decision is made against the monster's
real damage, defense and attack rate versus the bot's own defense, health and
chance to be hit — a monster's nominal level says little about its punch on the
high-end maps. An agility build's dodge therefore counts as the defense it
really is, and better gear opens tougher maps, exactly like for a player.

Map access follows the game's warp list, and a bot travels on a player's terms:
it enters a map only if its level may legally warp there, it meets the map's own
requirements, and it pays the warp's fare out of its own Zen. A bot which finds
itself on a map it may not be on (after a reset, for instance) leaves for the
best map it may use. The map it reached is persisted, so a restarted bot wakes up
where it stopped.

Which map it goes to is drawn rather than maximized. The maps of a level band
differ by a few monster levels, so always taking the strongest one made it every
bot's answer and left the rest of the band deserted. The best map still wins
about a third of the picks and the runners-up split the rest, so the population
spreads over the maps a player of that band would choose between. Every map in
the draw is one the bot may legally reach, can afford, and which is better than
where it stands - the draw only decides between improvements.

A map can pass every check and still pay nothing: the monsters the bot may fight
are a rare kind among ones it must refuse, or other hunters empty the grounds
first. The bot notices the way a player would, by having landed no hit in
minutes, and steps down to easier ground one notch at a time until it finds
something it can farm; the regular map choice carries it back up as its level and
gear recover. A bot which cannot afford any trip at all walks home to its class
town for free, so it is never stranded on ground it cannot earn on.

### Fighting and progressing

A bot fights with the strongest skill of its class it has learned and can pay
for; casters keep their distance and drink mana. Between skills worth about the
same it takes the one with the longer reach - the flat bonus of a spell is a
rounding error next to a high-level character's own damage, while three tiles of
range are three tiles at any level. Skills the game only activates during a
castle siege are left out, and so are a pet's skills unless the pet is actually
equipped: Plasma Storm draws its damage from the Fenrir, but the attribute behind
it is derived from the character's own stats, so nothing but the pet slot tells a
mounted character from one riding nothing. Mount-bound skills stay out entirely
instead: bots neither learn nor use them (even if a looted pet ends up in the
pet slot). Skills are learned like a human
player learns them: a freshly generated bot starts with the skills its start
level and stats entitle it to (a fresh level-1 character almost none, a veteran
a plausible kit up to its level), and from then on it loots skill orbs and
scrolls from the ground and consumes them - never granted magically on level-up.
A scroll which does not drop yet where the bot hunts stays unknown until the bot
gets there, and skill-orb pickup follows the same upgrade-items toggle as gear.
Once learned, the class buffs are kept up on their own. Mount-bound previously
learned skills go quiet on their own (they are never selected), but scroll skills
a character learned too early keep working - regenerating the population with
`Reset bots` is the way to a clean slate.

A skill the character cannot currently cast is passed over, in the attack
rotation and in the buffs alike. That is not the same as not having learned it: a
reset keeps every skill but takes back the level which unlocked it, so a veteran
back at level 12 still owns Swell Life, which asks for level 120. The game
refuses such a cast silently, so a character which kept trying would simply stand
there — buffing something that never takes effect, and never getting as far as
attacking.

Level-up points follow a per-class build from the community stat guides,
independent of the server type: the class decides the stats, and on reset
servers the vitality a character actually receives is capped at a modest,
per-bot target — shield and agility-based defense tank there, while classic
servers keep the guide's plain vitality percentage. Classes with two viable
archetypes (a warrior or a wizard Magic Gladiator, a pure or an energy Blade
Knight, an archer or a supporter Elf) roll one per bot, and a stat which hits a
server's maximum overflows into the rest of the build.
The build's proportions apply to everything a character has invested, not to
each level-up's handful of points on its own, so the small shares — a wizard's
strength, a supporter's agility — grow over the levels too, and a character
which is off its build (from before this rule, or from a reset which keeps the
stats) is evened out over its next level-ups: its stats above their share wait
until the others caught up.

Before the build gets its points, the gear does. A bot keeps the strength,
agility, energy or vitality its worn weapon, shield and armor require one item
level up — it takes a piece off to apply a jewel and has to be able to put it
back on — and plans for the best weapon and armor it can find at its level:
monster drops whose drop level and level requirement it reaches. Of those, it
takes the one which costs its build the least among the nearly best, and none
which would take more than half of all its points beyond what the build invests
anyway, or more points than it has. That is why a supporter Elf invests the
agility of an armor set, and why a top set out of reach (a Titan Armor at level
150) doesn't swallow a knight's build. Wings, pets and jewelry need only a level
and play no part in it.

Bots evolve like players do. The second-generation class change happens at level
200 — the same assignment the class-change quest performs — and the master class
at the game's maximum level, followed by a relog, because the master attributes
only mount when a character enters the world. Master points go into the master
skill tree through the regular action, with its rank gates and skill
requirements, preferring passives which boost a stat and strengtheners of skills
the bot actually uses; a bonus tied to a weapon type the bot does not fight with
is never bought. On a server with the reset feature, a bot only masters once its
reset limit is exhausted — while resets remain, resetting is what players do, so
the bots do it too.

A mastered bot changes what it hunts. Master experience is only granted for
monsters of at least the configured
[minimum monster level for master experience](../admin-panel/game-configuration.md#general)
(95 in the default configuration), and a character at the maximum level earns
nothing else — so below that line a kill pays a mastered bot nothing at all. It
therefore looks for maps which hold such monsters, and takes the weakest ones
above the line rather than the strongest: master experience hardly grows with
the monster's level, so the cheapest kill above it is the best one. Those
monsters carry 40.000+ health, well beyond the hit budget a bot's usual gear
affords, so the budget is stretched for them — a slow fight it survives beats a
quick one worth nothing. What is not stretched is its survivability: a monster
whose hits the bot cannot take is refused, mastered or not.

### Items and money

Dropped gear is judged before it is picked up: a bot collects what it can wear
and what is worth money, and leaves the rest lying. An upgrade is put on through
the regular move-item action, with the whole swap planned first — which slot,
and which pieces have to come off, including the other hand for a two-handed
weapon. If the engine refuses the equip after all, the old gear goes straight
back on. The replaced piece stays in the backpack and is sold on the next trip
to town, rather than being dropped where the next bot would pick it up again.

A merchant trip is the only moment a bot can turn loot into anything, so it goes
whenever it has something to gain there: the backpack is filling with junk, the
potions are running low, a jewel is waiting to be used, or a surplus is waiting
to be sold. Restocking needs the means to pay for it, though - Zen, or loot to
sell once it is there. A broke bot buys nothing, so the trip would leave it just
as short as it set out, and it would set out again instead of hunting, which is
the only way it could have earned the money. It picks the merchant which sells what it needs right now, and on a
map whose merchants sell no potions while it needs some, it warps home to a real
town instead. While the shop dialog visibly occupies it, the bot sells its junk,
repairs its gear — which is what earns the NPC's discount — and buys potions and,
where a shop offers them, jewels. It buys the smallest potion which suits its
level and its health or mana, and keeps the Zen for the highest warp fare its
level allows.

Only Jewels of Bless, Soul, Life and Chaos are collected, and only up to the
configured stock — Chaos only by a bot which wears a lucky piece it can still
mix: a bot does not trade and uses no other crafting, so any other kind would be
a backpack slot it never gets back. Bless, Soul and Life are spent
on its own equipment through the regular consume action, with the same success
rates and failure penalties a player faces, and with the caution a player shows:
a Soul is only risked where a failure cannot destroy the item's level.

From +9 on, a bot takes its worn weapon, shield and armor pieces to the Chaos
Goblin — warping to a map where one stands, Noria in Season 6, and paying the
fare — and mixes them up to +15, one level at a time, as the goblin's +10 to +15
combinations configure it, with their jewels, price and success rate. Like most
players, it only puts pieces with luck into the machine, and only when it could
wear the piece one level up on its base stats and has room in its backpack for
it. A failure costs it the
piece, as it costs a player: the bot goes without until it finds another one.
Wings, pets and jewelry never go in.

A bot which reaches the server's maximum inventory money can no longer sell
anything — the money simply does not fit. What it cannot sell it keeps, and
destroys only what has no other way out: jewels beyond its stock, and, while the
backpack is genuinely full, junk gear. The repair bill is what normally keeps it
away from that limit in the first place.

Wings do not drop, so bots earn them at the classic milestones instead — the
first pair at level 180, the second at 280 and the third, master-only pair at
400. Which class wears which pair comes from the item data, and the outgrown
pair is destroyed rather than dropped.

### Mini game events

Bots don't take part in Blood Castle, Devil Square, Chaos Castle or any other
mini game event: neither on their own, nor with a player whose party they are in.
The places, the monsters and the rankings of the events belong to the players. When
the leader of its party enters an event, a bot stays outside and goes on hunting.

### Company and rhythm

Bots hunt in parties of two to five, grouped by level so the whole party can
hunt the leader's maps. Each party holds exactly one energy elf buffer and
one of each build at most, and buffers group up whenever a party can be
formed around them. Generation sizes the buffer count to the expected party
count. The elf heals, the buffs are shared,
the party experience bonus applies. Parties re-form every hour.

A player may invite a bot into their own party: it accepts after a human-like
pause of a few seconds, as long as it is not in the middle of an errand. There is
no level gate — just like HNMO's own party action, a bot accepts an inviter of
any level, since it is the player who invites, and once it joins it stays for the
whole session. A living player takes precedence over the bot's own company
— a bot hunting with other bots leaves them for the inviter, and breaks that bot
party up if it was leading it, so a player never has to guess which bot happens
to be free. In a party the bot follows its leader — in town too, and back from a
fight once it falls more than twelve tiles behind — and defers a due reset, leaving
only on the engine's own terms: when the party disbands, when it is kicked,
when the leader enters a map it may not access, ten minutes after every human
companion has disconnected without reconnecting, or before the bot's own logout
(the presence rotation or a fault restart stops it).

A bot fights back when a player attacks it, but only as far as the game's own
PvP rules allow: inside the active self-defense window, or against a player
already flagged as a killer. It can therefore never be provoked into becoming an
outlaw that players could farm for free. It remembers who hit it, and a killed
bot walks back to its killer — waiting for a legal opening rather than taking
one.

A bot answers a private message after a few seconds, in Vietnamese or English, and tells a player
with a short private message why nothing comes of a letter, a trade, a duel or a friendship. It knows
where it is, what it hunts, its level and class, when the next event starts, and which map suits the level of the asking
player and how to get there; it remembers the subject, so "another one?" works. When it doesn't understand a message, it
says so. It never claims to be a person. A player gets at most 15 answers from the same bot within ten minutes, or five
when the host switches the longer conversations off; the last one says that the bot is busy. The host can also switch all
answers off.

In a party with a player, a bot attacks the monster the player attacks, if it is one the bot can fight. When the player who
leads the party dies, the bot says so and holds the place for up to two minutes, until the player is back. The host can switch
this off.

A bot which is nearly dead steps back from the monsters for a few seconds and heals itself. Where monsters killed it twice within
half an hour, it hunts somewhere else for a while; after three deaths on a map it leaves the map for 45 minutes. It also
leaves a place where two or more other bots have hunted for a while. The host can switch
this off.

Bots found small guilds of their own, at most one for every 15 bots of the population and up to 10 members each, and join
them over the hours. These guilds take no part in guild wars, alliances or the castle siege, and
players can't join them. The host can switch this off; guilds which exist already stay.

Each bot has its own character, which stays the same after a restart: its usual hours to play, and a leaning to training, fighting
or talking. It decides who comes and goes in the rotation below, how long a bot talks, and how often it comes back for revenge. The
number of bots online doesn't change. The host can switch this off.

Bots can sell simple gear (off by default). A bot then picks up beginners' gear which monsters drop, and after its shopping in town
it opens a personal store for ten minutes. The price in zen is what a merchant asks, and always more than a merchant pays. Excellent,
ancient and socket items, jewels, anything above +3 and everything a player dropped are never sold. An account can buy 5 items a day
from bots; the host can change this number.

Over the day, the presence rotation logs bots in and out: fewest in the early
morning, most in the evening, one at a time and at irregular intervals, so the
population ebbs and flows instead of appearing and vanishing in blocks. A bot which is in a
party with a player is never logged out by it.

### Keeping itself alive

The engine's attribute system is not thread-safe, and a lost race can corrupt a
character's attribute graph for good. A bot which hits it stops playing and
throws on every following tick. Rather than leave it lying there, a bot counts
the ticks which fail in a row and, after twenty of them, has itself restarted: a
fresh login rebuilds the attribute graph and heals it — the same thing a player
would do. A single failing tick is skipped, as before.

## What it costs

Measured on a 12-core host, as a rough guide for capacity planning:

| Population | CPU | Memory |
| --- | --- | --- |
| 250 bots | ~0.35 core | ~760 MB |
| 1100 bots | ~1.7 cores | ~1.2 GiB |

Generating a fresh population costs about a second per account (the password
hash dominates); starting an existing one of 1100 bots takes some 15 seconds.

## Known limitations

- **The engine's races are hit more often.** Neither `MagicEffectsList` nor
  `ComposableAttribute` is thread-safe, and a thousand bots run into them more
  often than human players do: a few caught exceptions per minute. A bot whose
  attribute graph gets corrupted restarts itself (see above); a real fix belongs
  into the engine, not into the bots.
- **Master skills which cost ten points at once are never learned.** A bot
  invests every point as it earns it, so it never holds ten of them, and the
  branches of the tree behind such a skill stay untouched.
- **The Summoner's enemy debuffs (Sleep, Weakness, Innovation) are unused.**
  Deliberate: they would be cast through the buff rotation, which would have the
  bot put itself to sleep. A cast-on-enemy path in the combat handler would be
  needed.
- **Bots never buy equipment.** They wear what they find, so their gear lags
  behind their level, and a bot at the maximum level is weaker than a player of
  the same level would be. It is the reason a mastered bot needs a stretched hit
  budget to reach the monsters which pay master experience at all. Letting bots
  spend their money on gear would close the loop; they earn plenty of it.
- **Bots do no quests and do not trade with players.** Deliberate scope. The
  quests which matter for progression (the class changes) are performed
  directly, and trading would be an abuse surface.
- **Adding a game server to a running deployment does not spread the bots onto
  it before a restart.** Deliberate: moving a bot between two running servers
  would animate one account from two persistence contexts, which corrupts the
  character.
- **Populations generated before buffer-planned parties hold too few
  buffers.** Parties need one buffer each and refuse to form without one,
  so an old population mostly hunts solo. Set `Reset bots` to regenerate
  with the planned buffer count; the server log warns at startup while
  buffers are short.

## Enabling it on a server

1. Enable the *Bots* plugin on the [Plugins page](../admin-panel/plugins.md)
   and set the number of accounts. Each account animates up to five characters,
   so 50 accounts × 5 = 250 bots.
2. Check that the population fits. The bots of a game server may occupy
   `Bot capacity %` of its player limit — with the default of 60 %, a server for
   1000 players hosts up to 600 bots. What does not fit stays offline, and the
   plugin says so in the [log](../admin-panel/logs-and-monitoring.md): raise the
   player limit, raise the share, or add a game server, over which the
   population then spreads by itself.
3. Restart the server — or use *Reload configuration and restart all game
   servers* on the [Servers page](../admin-panel/servers.md). The population is
   generated on the first start and reloaded afterwards.
4. To build a fresh population, set `Reset bots`: it deletes the old one,
   generates a new one, and clears the flag again.
5. To stop the bots without losing them, uncheck `Enabled`: they log out within
   a few seconds and nothing is deleted, so checking it again brings the same
   characters back. To get rid of them for good, set `Purge bots` — it deletes
   every bot account with its characters, items and storages, and leaves the
   feature switched off.

// Deterministic lifecycle teardown helper for event listeners, timers, rAF handles,
// and disposable WebGL/canvas/audio resources (zero dependencies, strict TypeScript).

export interface Disposable {
  dispose(): void;
}

export interface EventTargetLike {
  addEventListener(type: string, listener: (...args: unknown[]) => void, options?: unknown): void;
  removeEventListener(type: string, listener: (...args: unknown[]) => void, options?: unknown): void;
}

export interface TimerRuntime {
  setInterval(fn: () => void, ms: number): unknown;
  clearInterval(id: unknown): void;
  setTimeout(fn: () => void, ms: number): unknown;
  clearTimeout(id: unknown): void;
  requestAnimationFrame(fn: (ts: number) => void): number;
  cancelAnimationFrame(id: number): void;
}

export class DisposalBag implements Disposable {
  private cleanups: Array<() => void> = [];
  private disposed = false;

  get size(): number {
    return this.cleanups.length;
  }

  get isDisposed(): boolean {
    return this.disposed;
  }

  add(cleanup: () => void): void {
    if (this.disposed) {
      cleanup();
      return;
    }
    this.cleanups.push(cleanup);
  }

  track<T extends Disposable>(resource: T): T {
    this.add(() => resource.dispose());
    return resource;
  }

  listen(
    target: EventTargetLike,
    type: string,
    listener: (...args: unknown[]) => void,
    options?: unknown,
  ): void {
    target.addEventListener(type, listener, options);
    this.add(() => target.removeEventListener(type, listener, options));
  }

  setInterval(runtime: Pick<TimerRuntime, 'setInterval' | 'clearInterval'>, fn: () => void, ms: number): unknown {
    const id = runtime.setInterval(fn, ms);
    this.add(() => runtime.clearInterval(id));
    return id;
  }

  setTimeout(runtime: Pick<TimerRuntime, 'setTimeout' | 'clearTimeout'>, fn: () => void, ms: number): unknown {
    const id = runtime.setTimeout(fn, ms);
    this.add(() => runtime.clearTimeout(id));
    return id;
  }

  requestAnimationFrame(
    runtime: Pick<TimerRuntime, 'requestAnimationFrame' | 'cancelAnimationFrame'>,
    fn: (ts: number) => void,
  ): number {
    const id = runtime.requestAnimationFrame(fn);
    this.add(() => runtime.cancelAnimationFrame(id));
    return id;
  }

  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    const pending = this.cleanups;
    this.cleanups = [];
    for (let i = pending.length - 1; i >= 0; i--) {
      try {
        pending[i]();
      } catch {
        // Best-effort LIFO teardown: never skip remaining cleanups if one throws.
      }
    }
  }
}

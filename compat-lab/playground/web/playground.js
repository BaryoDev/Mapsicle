// The API for a page. See README.md.

const DEFAULT_LIMIT = 10_000;
const COMPILE_LIMIT = 120_000;

const base = new URL('./', import.meta.url);

function startWorker() {
  const script = new URL('playground-worker.js', base).href;
  try {
    return new Worker(script, { type: 'module' });
  } catch {
    // A page on another origin than its files cannot start a worker from them, but can import them.
    const shim = new Blob([`import ${JSON.stringify(script)};`], { type: 'text/javascript' });
    return new Worker(URL.createObjectURL(shim), { type: 'module' });
  }
}

/**
 * @param {{onProgress?: (p: {loaded: number, total: number}) => void,
 *          onState?: (state: 'loading' | 'ready' | 'busy' | 'failed') => void}} [options]
 */
export function createPlayground(options = {}) {
  let runtime;
  let current = null;
  let queue = Promise.resolve();

  function boot() {
    const worker = startWorker();
    const mine = { worker, dead: false };
    mine.ready = new Promise((resolve, reject) => {
      mine.resolve = resolve;
      mine.reject = reject;
    });
    mine.ready.catch(() => {});
    worker.onmessage = ({ data }) => receive(mine, data);
    worker.onerror = event => {
      event.preventDefault?.();
      receive(mine, { kind: 'dead', value: event.message || 'the worker script could not be loaded' });
    };
    runtime = mine;
    options.onState?.('loading');
    return mine;
  }

  function receive(from, { kind, value }) {
    if (from !== runtime || from.dead) return;
    if (kind === 'progress') options.onProgress?.(value);
    if (kind === 'ready') {
      from.isReady = true;
      from.resolve();
      if (!current) options.onState?.('ready');
    }
    if (kind === 'output' && current) {
      current.output += value;
      current.onOutput?.(value);
    }
    if (kind === 'started') current?.started();
    if (kind === 'result') current?.finish(value);
    if (kind === 'dead') {
      from.dead = true;
      if (from.isReady && current) {
        end({ died: true, error: `The .NET runtime in the page ended: ${value.replace(/\.$/, '')}. It was started again.` });
        return;
      }
      // Nobody waits for an answer, and starting again might end in the same way for ever, so that is
      // left to the next call.
      from.reject(new Error(value));
      from.worker.terminate();
      options.onState?.('failed');
    }
  }

  /** Kills the runtime, answers the call in progress with what is known, and starts a new one. */
  function end(outcome) {
    runtime.dead = true;
    runtime.worker.terminate();
    const call = current;
    boot();
    call?.finish(outcome);
  }

  function call(name, args, { timeoutMs, onOutput, untilStarted = false }, empty) {
    const answer = queue.then(async () => {
      if (runtime.dead) boot();
      const result = { ...empty, stopped: false, timedOut: false, died: false };
      try {
        await runtime.ready;
      } catch (error) {
        return { ...result, died: true, error: `The .NET runtime could not be started: ${error.message}` };
      }
      options.onState?.('busy');
      const outcome = await new Promise(resolve => {
        let timer;
        let begun = performance.now();
        const limit = (ms, what) => {
          clearTimeout(timer);
          timer = setTimeout(() => end({ timedOut: true, error: `Stopped after ${ms / 1000} s: ${what}` }), ms);
        };
        const inTime = () => {
          begun = performance.now();
          limit(timeoutMs, 'the time limit was reached.');
        };
        current = {
          output: '',
          onOutput,
          started: inTime,
          finish(value) {
            clearTimeout(timer);
            const { output } = current;
            current = null;
            // Killed calls have no answer from the runtime, only what it sent before.
            resolve({ milliseconds: performance.now() - begun, ...('output' in empty ? { output } : {}), ...value });
          },
        };
        if (untilStarted) limit(COMPILE_LIMIT, 'the snippet was still being compiled.');
        else inTime();
        runtime.worker.postMessage({ call: name, arguments: args });
      });
      if (runtime.isReady) options.onState?.('ready');
      return { ...result, ...outcome };
    });
    queue = answer.catch(() => {});
    return answer;
  }

  boot();

  return {
    /** Resolves when the runtime can take a call, and rejects when it cannot be loaded. */
    get ready() { return runtime.ready; },

    get busy() { return current !== null; },

    run: (code, { timeoutMs = DEFAULT_LIMIT, onOutput } = {}) =>
      call('run', { code: String(code) }, { timeoutMs, onOutput, untilStarted: true },
        { ok: false, output: '', diagnostics: [], error: null, milliseconds: 0, compileMilliseconds: 0 }),

    deep: (levels, shape = 'property', { timeoutMs = 60_000 } = {}) => {
      const wanted = Math.min(Math.max(Math.trunc(Number(levels)) || 0, 0), 2_147_483_647);
      return call('deep', { levels: wanted, shape: String(shape) }, { timeoutMs },
        { ok: false, shape: String(shape), levelsIn: wanted, levelsOut: null, exceptionType: null, error: null, milliseconds: 0 });
    },

    migrate: (files, { timeoutMs = 120_000 } = {}) =>
      call('migrate', { files }, { timeoutMs },
        { ok: false, outcome: '', exitCode: null, files: {}, diff: '', findings: [], report: '', error: null, milliseconds: 0 }),

    /** Kills the call in progress, if there is one. Calls that wait behind it still run. */
    stop() {
      if (current) end({ stopped: true, error: 'Stopped.' });
    },
  };
}

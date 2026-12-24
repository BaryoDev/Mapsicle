# Playground

The drop-in, the C# compiler and the migration command in a browser tab, as plain files with relative paths.

    ./build.sh <folder>                        # MIGRATE_DIR=<path to src/Mapsicle.Migrate> if it is not in this tree
    node test/playground.test.cjs <folder>
    node test/serve.cjs <folder> 8080          # to try the test page, index.html

A page needs `playground.js`, `playground-worker.js` and `runtime/`. `snippets.json` is a list of `{id, title, code}`.

    import { createPlayground } from './playground.js';
    const p = createPlayground({ onState, onProgress });   // 'loading' 'ready' 'busy' 'failed'; {loaded, total} files
    await p.ready;                                         // rejects if the files cannot be loaded; the next call tries again
    await p.run(code, { timeoutMs: 10000, onOutput });     // {ok, output, diagnostics, error, milliseconds, compileMilliseconds}
    await p.deep(levels, 'property');                      // or 'constructor', 'list': {ok, shape, levelsIn, levelsOut, exceptionType, error, milliseconds}
    await p.migrate({ 'App/App.csproj': '...' });          // {ok, exitCode, outcome, files, diff, findings, report, error, milliseconds}
    p.stop();                                              // ends the call in progress; p.busy says if there is one

Calls never reject and run one at a time. Every answer also has `stopped`, `timedOut` and `died`: in those three cases the runtime was killed and a new one is loading.
A diagnostic is `{id, severity, message, line, column, endLine, endColumn}`, counted from 1. `migrate` returns only the files that changed, asks no package feed and runs no tests.

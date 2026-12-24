// Runs in a Web Worker, so that a snippet that never ends, or that takes the runtime down, can be
// killed without the page. One .NET runtime lives here. Any exception that reaches this script came
// from the runtime itself, because the C# side catches its own, and it means the runtime is gone.

// Without this dotnet.js takes a worker that has a message handler for one of its own threads, and
// then waits for ever to be told what to do.
self.dotnetSidecar = true;

const send = (kind, value) => self.postMessage({ kind, value });

const starting = (async () => {
  const { dotnet } = await import(new URL('./runtime/dotnet.js', import.meta.url).href);
  const runtime = await dotnet
    // The host may serve a script with something added to it, which an integrity check would refuse.
    .withConfig({ disableIntegrityCheck: true, disableNoCacheFetch: true })
    // Room for new objects before the collector runs. The default is 4 MB, and at that size this
    // runtime aborts now and then when it collects while an exception is thrown about 1,500 levels
    // or more down in a map, whichever exception it is.
    .withEnvironmentVariable('MONO_GC_PARAMS', 'nursery-size=64m')
    .withModuleConfig({
      onDownloadResourceProgress: (loaded, total) => send('progress', { loaded, total }),
    })
    .create();
  runtime.setModuleImports('page', {
    output: text => send('output', text),
    started: () => send('started'),
  });
  await runtime.runMain('Playground', []);
  const { Mapsicle } = await runtime.getAssemblyExports('Playground');
  return Mapsicle.Playground.Exports;
})();

// What nobody was waiting for, such as an exception out of an async void method.
self.addEventListener('error', event => send('dead', describe(event.error ?? event)));
self.addEventListener('unhandledrejection', event => send('dead', describe(event.reason)));

const calls = {
  run: (api, { code }) => api.Run(code),
  deep: (api, { levels, shape }) => api.Deep(levels, shape),
  migrate: (api, { files }) => api.Migrate(JSON.stringify(files)),
};

// The runtime says why it ends on the console, in one line and then a stack trace that can be
// thousands of lines long, and throws an error that only has the exit code.
const lastWords = [];
console.error = (...parts) => {
  const line = parts.join(' ').split('\n')[0].trim();
  if (line && lastWords.length < 3) lastWords.push(line.slice(0, 300));
};

const describe = error => {
  const said = lastWords.find(line => /exception|\[mono\]/i.test(line) && !/^unhandled exception:$/i.test(line)) ?? lastWords[0];
  return [error?.message ?? error, said].filter(part => part && part !== 'undefined').join(', ') || 'no reason was given';
};

starting.then(api => {
  send('ready');
  // The first compile takes seconds, so one is done before anyone waits for it.
  api.WarmUp();
}).catch(error => send('dead', describe(error)));

self.onmessage = async ({ data }) => {
  try {
    const api = await starting;
    send('result', JSON.parse(await calls[data.call](api, data.arguments)));
  } catch (error) {
    send('dead', describe(error));
  }
};

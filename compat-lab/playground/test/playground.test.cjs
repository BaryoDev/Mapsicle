// node test/playground.test.cjs <built folder>
// Opens the built page in Chromium from a plain server, under the policy of the page's host.
const assert = require('assert/strict'), fs = require('fs'), path = require('path');
const { chromium } = require('playwright');
const { serve } = require('./serve.cjs');

const folder = path.resolve(process.argv[2] ?? path.join(__dirname, '../dist'));

const EXPECTED = {
  simple: '7 Ada 129.50 [Tea, Cups]\n',
  mapfrom: 'Ada Lovelace, 36, email: not shared, notes: none\nBack again: Ada\n',
  profile: 'A-100 for Grace in Manila, total 21.0\n  2 x Tea\n  4 x Cups\n',
  records: 'ProductDto { Name = Tea, Price = 4.5, MakerName = Baryo }\nTea (4.5)\n',
  projectto: /^Book\[\]\.Select\(.*new BookDto\(\).*\)\.Where\(.*\)\nDune by Herbert, 2 reviews\n$/,
  deep: 'Caught MappingTooDeepException\nStill running\n',
};
const HELLO = 'Console.WriteLine("hello");';
const TOO_DEEP = 'AutoMapper.MappingTooDeepException';

let failed = 0;
async function test(name, body) {
  const begun = Date.now();
  try {
    await body();
    console.log(`ok    ${name} (${Date.now() - begun} ms)`);
  } catch (error) {
    failed++;
    console.log(`FAIL  ${name}\n${error.stack}`);
  }
}

function checkFiles() {
  const files = fs.readdirSync(folder, { recursive: true, withFileTypes: true }).filter(f => f.isFile()).map(f => path.join(f.parentPath, f.name));
  const sizes = files.map(f => fs.statSync(f).size), total = sizes.reduce((a, b) => a + b, 0);
  console.log(`      ${files.length} files, ${(total / 1e6).toFixed(1)} MB, largest ${(Math.max(...sizes) / 1e6).toFixed(1)} MB`);
  assert.ok(files.length < 150, 'under 150 files');
  assert.ok(total < 40e6, 'under 40 MB');
  assert.deepEqual([...new Set(files.map(f => path.extname(f)))].filter(e => !['.html', '.js', '.json', '.wasm', '.dat'].includes(e)), []);
}

async function open(browser, options) {
  const { server, url } = await serve(folder, options);
  const page = await browser.newPage();
  const problems = [];
  page.on('request', r => { if (!/^(blob|data):/.test(r.url()) && !r.url().startsWith(url)) problems.push(`asked for ${r.url()}`); });
  page.on('response', r => { if (r.status() >= 400 && !r.url().endsWith('/favicon.ico')) problems.push(`${r.status()} ${r.url()}`); });
  page.on('console', m => { if (/Content Security Policy/i.test(m.text())) problems.push(m.text()); });
  page.on('pageerror', e => problems.push(e.message));
  page.on('crash', () => problems.push('the page crashed'));
  const begun = Date.now();
  await page.goto(url);
  await page.waitForFunction('window.playground');
  await page.evaluate(() => window.playground.ready);
  console.log(`      ready after ${Date.now() - begun} ms`);
  return {
    page, problems,
    run: (code, settings) => page.evaluate(([c, s]) => window.playground.run(c, s), [code, settings]),
    deep: (levels, shape) => page.evaluate(([l, s]) => window.playground.deep(l, s), [levels, shape]),
    async close() { await page.close(); server.close(); },
  };
}

(async () => {
  await test('the files are few, small and of ordinary kinds', checkFiles);
  const browser = await chromium.launch();

  // The second round is a host that does not know what a .wasm file is.
  for (const options of [{ prefix: '/' }, { prefix: '/some/folder/', wasmAsBinary: true }]) {
    console.log(`\nserved under ${options.prefix}, .wasm as ${options.wasmAsBinary ? 'application/octet-stream' : 'application/wasm'}`);
    const at = await open(browser, options);

    const snippets = JSON.parse(fs.readFileSync(path.join(folder, 'snippets.json'), 'utf8'));
    await test('there is an expectation for every snippet', () => assert.deepEqual(snippets.map(s => s.id).sort(), Object.keys(EXPECTED).sort()));
    for (const { id, code } of snippets) {
      await test(`snippet ${id}`, async () => {
        const result = await at.run(code);
        console.log(`      compiled in ${Math.round(result.compileMilliseconds)} ms, ran in ${Math.round(result.milliseconds)} ms`);
        assert.equal(result.error, null);
        assert.deepEqual(result.diagnostics, []);
        assert.equal(result.ok, true);
        if (EXPECTED[id] instanceof RegExp) assert.match(result.output, EXPECTED[id]);
        else assert.equal(result.output, EXPECTED[id]);
      });
    }

    await test('a compile error is answered with its place', async () => {
      const result = await at.run('Console.WriteLine("one");\nConsole.WriteLine(missing);');
      assert.equal(result.ok, false);
      assert.equal(result.output, '');
      assert.deepEqual(result.diagnostics.map(d => [d.id, d.severity, d.line, d.column]), [['CS0103', 'error', 2, 19]]);
    });

    await test('an exception is answered as text, after the output before it', async () => {
      const result = await at.run('Console.WriteLine("before"); throw new InvalidOperationException("boom", new Exception("inside"));');
      assert.deepEqual([result.ok, result.output, result.error], [false, 'before\n', 'System.InvalidOperationException: boom\n ---> System.Exception: inside']);
    });

    await test('an async snippet is awaited', async () => {
      assert.equal((await at.run('await Task.Delay(50); Console.WriteLine("later");')).output, 'later\n');
    });

    await test('an endless loop is stopped by hand, and the next snippet runs', async () => {
      const result = await at.page.evaluate(async () => {
        const running = window.playground.run('Console.WriteLine("started"); while (true) { }', { timeoutMs: 600_000, onOutput: () => setTimeout(() => window.playground.stop(), 300) });
        return running;
      });
      assert.deepEqual([result.ok, result.stopped, result.timedOut, result.output, result.error], [false, true, false, 'started\n', 'Stopped.']);
      assert.equal((await at.run(HELLO)).output, 'hello\n');
    });

    await test('an endless loop is stopped by the time limit', async () => {
      const result = await at.run('while (true) { }', { timeoutMs: 1000 });
      assert.deepEqual([result.ok, result.stopped, result.timedOut], [false, false, true]);
      assert.equal((await at.run(HELLO)).output, 'hello\n');
    });

    await test('a runtime that dies is reported and started again', async () => {
      const result = await at.run('int Down(int n) => Down(n + 1) + 1; Console.WriteLine("down"); Down(0);');
      assert.deepEqual([result.ok, result.died, result.output], [false, true, 'down\n']);
      assert.match(result.error, /StackOverflowException/);
      assert.equal((await at.run(HELLO)).output, 'hello\n');
    });

    for (const shape of ['property', 'constructor', 'list']) {
      await test(`deep, ${shape}: whole or a catchable exception`, async () => {
        for (const levels of [1, 1000]) {
          const result = await at.deep(levels, shape);
          assert.deepEqual([result.ok, result.levelsIn, result.levelsOut, result.error], [true, levels, levels, null]);
        }
        for (const levels of [3200, 30_000, 1_000_000]) {
          const result = await at.deep(levels, shape);
          assert.deepEqual([result.ok, result.levelsOut, result.died, result.exceptionType], [false, null, false, TOO_DEEP], result.error);
        }
        assert.equal((await at.deep(1000, shape)).levelsOut, 1000);
      });
    }

    await test('deep refuses what makes no sense', async () => {
      assert.equal((await at.deep(0, 'list')).exceptionType, 'System.ArgumentOutOfRangeException');
      assert.equal((await at.deep(5, 'circle')).exceptionType, 'System.ArgumentException');
    });

    await test('migrate edits the files it is given', async () => {
      if (!fs.existsSync(path.join(folder, 'runtime/Mapsicle.Migrate.wasm'))) {
        console.log('      SKIPPED: this build has no src/Mapsicle.Migrate');
        return;
      }
      const result = await at.page.evaluate(() => window.playground.migrate({
        'App/App.csproj': '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include="AutoMapper" />\n  </ItemGroup>\n</Project>\n',
        'Directory.Packages.props': '<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageVersion Include="AutoMapper" Version="15.0.1" />\n  </ItemGroup>\n</Project>\n',
        'App/Maps.cs': 'using AutoMapper;\n\npublic class Maps : Profile { }\n',
      }));
      assert.equal(result.error, null);
      assert.deepEqual([result.ok, result.exitCode, Object.keys(result.files).sort()], [true, 0, ['App/App.csproj', 'Directory.Packages.props']]);
      assert.doesNotMatch(result.files['App/App.csproj'], /"AutoMapper"/);
      assert.match(result.diff, /^-.*AutoMapper/m);
      assert.ok(result.findings.some(f => f.kind === 'Moved'));
      const outside = await at.page.evaluate(() => window.playground.migrate({ '../a.cs': '' }));
      assert.deepEqual([outside.ok, outside.files], [false, {}]);
    });

    await test('nothing was blocked, missing or asked of another host', () => assert.deepEqual(at.problems, []));
    await at.close();
  }

  await browser.close();
  console.log(failed ? `\n${failed} failed` : '\nall passed');
  process.exit(failed ? 1 : 0);
})();

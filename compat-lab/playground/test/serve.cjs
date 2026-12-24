// A plain static server with the content security policy of the page's host.
// node serve.cjs <folder> [port] [--wasm-as-binary]
const http = require('http'), fs = require('fs'), path = require('path');

const POLICY = "default-src 'self' blob: data:; script-src 'self' 'unsafe-inline' 'wasm-unsafe-eval' blob:; style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; connect-src 'self'";
const TYPES = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.json': 'application/json', '.wasm': 'application/wasm' };

function serve(folder, { port = 0, prefix = '/', wasmAsBinary = false } = {}) {
  const server = http.createServer((request, response) => {
    const name = decodeURIComponent(new URL(request.url, 'http://x').pathname);
    const file = path.join(folder, name.slice(prefix.length) || 'index.html');
    if (!name.startsWith(prefix) || path.relative(folder, file).startsWith('..') || !fs.existsSync(file) || !fs.statSync(file).isFile()) {
      response.writeHead(404).end();
      return;
    }
    const extension = path.extname(file);
    const type = extension === '.wasm' && wasmAsBinary ? 'application/octet-stream' : TYPES[extension] ?? 'application/octet-stream';
    response.writeHead(200, { 'Content-Type': type, 'Content-Security-Policy': POLICY });
    fs.createReadStream(file).pipe(response);
  });
  return new Promise(resolve => server.listen(port, '127.0.0.1', () => resolve({ server, url: `http://127.0.0.1:${server.address().port}${prefix}` })));
}

module.exports = { serve };

if (require.main === module) {
  const [folder, port] = process.argv.slice(2);
  serve(path.resolve(folder), { port: Number(port) || 8080, wasmAsBinary: process.argv.includes('--wasm-as-binary') }).then(({ url }) => console.log(url));
}

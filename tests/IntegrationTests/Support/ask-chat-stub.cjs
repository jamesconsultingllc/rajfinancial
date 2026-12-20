// Launch the local Functions host with a loopback-only Ollama stand-in (AB#1137).
const { spawn } = require('node:child_process');
const { createServer } = require('node:http');
const { resolve } = require('node:path');
const { createInterface } = require('node:readline');

const question = 'What is a budget?';
const rejectedQuestion = 'Describe the sample file.';
let fixtureRejections = 0;
let ready = false;
const server = createServer(async (request, response) => {
    if (request.method === 'GET' && request.url === '/ask-stub/ready') {
        response.writeHead(ready ? 204 : 503, { 'X-Ask-Stub-Rejections': fixtureRejections }).end();
        return;
    }
    if (request.method !== 'POST' || request.url !== '/api/chat') {
        response.writeHead(404).end();
        return;
    }

    try {
        let body = '';
        for await (const chunk of request.setEncoding('utf8')) {
            body += chunk;
            if (body.length > 65536) {
                response.writeHead(413).end();
                return;
            }
        }

        const { model, messages } = JSON.parse(body);
        const user = messages.at(-1);
        if (user.role !== 'user' || user.content !== question || user.images?.length) {
            if (user.role === 'user' && user.content === rejectedQuestion && !user.images?.length) {
                fixtureRejections++;
            }
            response.writeHead(400).end();
            return;
        }
        const content = JSON.stringify({ question, answer: 'A plan for income and spending.', citations: [] });
        response.writeHead(200, { 'Content-Type': 'application/x-ndjson' });
        response.end(JSON.stringify({
            model, created_at: new Date().toISOString(), message: { role: 'assistant', content }, done: true,
        }) + '\n');
    } catch (error) {
        if (request.destroyed && !request.complete) {
            console.warn('Ask stub: request aborted before the body was complete.');
            return;
        }
        if (!(error instanceof SyntaxError || error instanceof TypeError)) throw error;
        response.writeHead(400).end();
    }
});

server.listen(0, '127.0.0.1', () => {
    const { port } = server.address();
    const environment = Object.entries(process.env);
    const exclusions = environment.filter(([key]) => key.toLowerCase() === 'no_proxy')
        .flatMap(([, value]) => value.split(',').map(host => host.trim()).filter(Boolean));
    const noProxy = [...new Set([...exclusions, '127.0.0.1', 'localhost'])].join(',');
    const overrides = {
        Ai__DefaultProvider: 'Ollama',
        Ai__Providers__Ollama__BaseUrl: `http://127.0.0.1:${port}`,
        AzureFunctionsJobHost__fileWatchingEnabled: 'false',
        NO_PROXY: noProxy,
        no_proxy: noProxy,
    };
    // .NET resolves configuration keys case-insensitively and treats "__" as ":".
    const normalize = key => key.replaceAll('__', ':').toLowerCase();
    const reserved = new Set(Object.keys(overrides).map(normalize));
    const inherited = environment.filter(([key]) => !reserved.has(normalize(key)));

    // Windows Core Tools can be an npm .cmd shim. Keep the shell command entirely literal.
    const windows = process.platform === 'win32';
    const args = windows ? ['/d', '/c', 'func start --useHttps'] : ['start', '--useHttps'];
    const host = spawn(windows ? 'cmd.exe' : 'func', args, {
        cwd: resolve(__dirname, '..', '..', '..', 'src', 'Api'),
        env: { ...Object.fromEntries(inherited), ...overrides },
        stdio: ['inherit', 'pipe', 'inherit'],
    });
    createInterface({ input: host.stdout }).on('line', line => {
        console.log(line);
        if (!ready && line.includes('Host lock lease acquired')) {
            ready = true;
            console.log(`In the test terminal: $env:RAJFIN_ASK_STUB_PORT = '${port}'`);
            console.log(`Or in a POSIX shell: export RAJFIN_ASK_STUB_PORT=${port}`);
        }
    });
    host.once('exit', code => {
        ready = false;
        server.close();
        process.exitCode = code ?? 1;
    });
});

// Launch the local Functions host with a loopback-only Ollama stand-in (AB#1137).
const { spawn, spawnSync } = require('node:child_process');
const { createServer } = require('node:http');
const { resolve } = require('node:path');
const { createInterface } = require('node:readline');

const loopback = '127.0.0.1';
const functionsUrlSetting = 'FunctionsHost__BaseUrl';
const defaultFunctionsUrl = 'https://localhost:7071';
const maxPort = 65535;
const hostLeaseMessage = 'Host lock lease acquired';
const shutdownGraceMs = 5000;

// Readiness protocol consumed by AskStubHost.cs.
const stubPortSetting = 'RAJFIN_ASK_STUB_PORT';
const readyPath = '/ask-stub/ready';
const functionsPortHeader = 'X-Ask-Functions-Port';
const rejectionsHeader = 'X-Ask-Stub-Rejections';

// Match .NET's environment aliases, but never guess between competing overrides.
const normalize = key => key.replaceAll('__', ':').toLowerCase();
const environment = Object.entries(process.env);
const targets = environment.filter(([key]) => normalize(key) === normalize(functionsUrlSetting));
const baseUrl = targets.length === 0 ? defaultFunctionsUrl : targets[0][1];
const match = /^https:\/\/(?:localhost|127\.0\.0\.1):([1-9]\d{0,4})\/?$/i.exec(baseUrl);
const functionsPort = Number(match?.[1]);
if (targets.length > 1 || !Number.isInteger(functionsPort) || functionsPort > maxPort) {
    throw new Error(`Set a single ${functionsUrlSetting} to a local HTTPS origin with an explicit port.`);
}

const question = 'What is a budget?';
const answer = 'A plan for income and spending.';
const rejectedQuestion = 'Describe the sample file.';
const maxRequestCharacters = 65536;
const chatPath = '/api/chat';
let fixtureRejections = 0;
let ready = false;
const server = createServer(async (request, response) => {
    if (request.method === 'GET' && request.url === readyPath) {
        response.writeHead(ready ? 204 : 503, {
            [functionsPortHeader]: functionsPort,
            [rejectionsHeader]: fixtureRejections,
        }).end();
        return;
    }
    if (request.method !== 'POST' || request.url !== chatPath) {
        response.writeHead(404).end();
        return;
    }

    try {
        let body = '';
        for await (const chunk of request.setEncoding('utf8')) {
            body += chunk;
            if (body.length > maxRequestCharacters) {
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
        const content = JSON.stringify({ question, answer, citations: [] });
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

server.listen(0, loopback, () => {
    // A custom Functions port can fall inside the OS ephemeral port range.
    if (server.address().port === functionsPort) {
        server.close(() => server.listen(0, loopback, startFunctions));
        return;
    }
    startFunctions();
});

function startFunctions() {
    const { port } = server.address();
    if (port === functionsPort) throw new Error('The chat stub could not obtain a separate loopback port.');
    const exclusions = environment.filter(([key]) => key.toLowerCase() === 'no_proxy')
        .flatMap(([, value]) => value.split(',').map(host => host.trim()).filter(Boolean));
    const noProxy = [...new Set([...exclusions, loopback, 'localhost'])].join(',');
    const overrides = {
        Ai__DefaultProvider: 'Ollama',
        Ai__Providers__Ollama__BaseUrl: `http://${loopback}:${port}`,
        AzureFunctionsJobHost__fileWatchingEnabled: 'false',
        NO_PROXY: noProxy,
        no_proxy: noProxy,
    };
    const reserved = new Set(Object.keys(overrides).map(normalize));
    const inherited = environment.filter(([key]) => !reserved.has(normalize(key)));

    // Windows Core Tools can be an npm .cmd shim. Only the validated integer reaches cmd.
    const windows = process.platform === 'win32';
    const start = ['start', '--useHttps', '--address', loopback, '--port', String(functionsPort)];
    const args = windows ? ['/d', '/c', 'func', ...start] : start;
    const host = spawn(windows ? 'cmd.exe' : 'func', args, {
        cwd: resolve(__dirname, '..', '..', '..', 'src', 'Api'),
        env: { ...Object.fromEntries(inherited), ...overrides },
        stdio: ['inherit', 'pipe', 'inherit'],
        detached: !windows, // On POSIX, give only this host and its workers a process group.
    });
    let stopping = false;
    let canRetry = false;
    let exited = false;
    let shutdownTimer;
    function removeHandlers() {
        process.off('SIGINT', stopHost);
        process.off('SIGTERM', stopHost);
        process.off('SIGHUP', stopHost);
        process.off('exit', stopOnLauncherExit);
    }
    function stopOnLauncherExit() {
        // Node runs no timers once exit begins, so finish a pending escalation or make one final stop now.
        if (!windows) {
            stopHost();
            if (shutdownTimer) finishGroup();
            return;
        }
        const owed = !stopping || canRetry || shutdownTimer !== undefined;
        clearTimeout(shutdownTimer);
        shutdownTimer = undefined;
        if (owed && host.pid && !exited && !stopWindowsTree()) {
            console.error('Ask stub: could not stop the Functions process tree before exit.');
        }
    }
    function stopWindowsTree() {
        // The npm shim runs under cmd.exe; terminating only cmd would orphan its workers.
        const result = spawnSync(resolve(process.env.SystemRoot, 'System32', 'taskkill.exe'),
            ['/PID', String(host.pid), '/T', '/F'], { windowsHide: true, timeout: shutdownGraceMs });
        return result.status === 0;
    }
    function signalGroup(signal) {
        try {
            process.kill(-host.pid, signal);
        } catch (error) {
            if (error.code !== 'ESRCH') console.error('Ask stub: could not signal the Functions process group.');
        }
    }
    function finishGroup() {
        clearTimeout(shutdownTimer);
        shutdownTimer = undefined;
        signalGroup('SIGKILL');
    }
    function retryWindowsStop() {
        shutdownTimer = undefined;
        if (!exited && !stopWindowsTree()) {
            console.error('Ask stub: could not stop the Functions process tree. Press Ctrl+C to retry.');
            canRetry = true;
        }
    }
    function stopHost() {
        if ((stopping && !canRetry) || !host.pid || (windows && exited)) return;
        stopping = true;
        canRetry = false;
        ready = false;
        if (windows) {
            if (!stopWindowsTree()) shutdownTimer = setTimeout(retryWindowsStop, shutdownGraceMs);
        } else {
            signalGroup('SIGTERM');
            shutdownTimer = setTimeout(finishGroup, shutdownGraceMs);
        }
    }
    process.on('SIGINT', stopHost);
    process.on('SIGTERM', stopHost);
    process.on('SIGHUP', stopHost);
    process.once('exit', stopOnLauncherExit);
    createInterface({ input: host.stdout }).on('line', line => {
        console.log(line);
        if (!stopping && !exited && !ready && line.includes(hostLeaseMessage)) {
            ready = true;
            console.log(`In the test terminal: $env:${stubPortSetting} = '${port}'`);
            console.log(`Or in a POSIX shell: export ${stubPortSetting}=${port}`);
        }
    });
    host.once('exit', () => {
        exited = true;
        ready = false;
        if (windows) {
            // No live PID to retry. Restore Ctrl+C even if a worker still holds the pipe.
            clearTimeout(shutdownTimer);
            removeHandlers();
            if (canRetry) console.error('Ask stub: host exited after the failed stop. Press Ctrl+C to exit if needed.');
        } else {
            stopHost();
        }
    });
    // The host can exit before its workers close their inherited output pipe.
    host.once('close', code => {
        clearTimeout(shutdownTimer);
        // A worker with redirected output can outlive both the host and its pipe.
        if (!windows && shutdownTimer) finishGroup();
        removeHandlers();
        server.close();
        process.exitCode = code ?? 1;
    });
}

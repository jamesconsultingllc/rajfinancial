// Run with node --test tests/IntegrationTests/Support/ask-chat-stub.tests.cjs
const assert = require('node:assert/strict');
const { EventEmitter } = require('node:events');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const { runInNewContext } = require('node:vm');

const launcher = readFileSync(path.join(__dirname, 'ask-chat-stub.cjs'), 'utf8');

// Model both platforms without starting Core Tools or sending any real signals.
// `ports` lists the OS-assigned stub ports in order; `probe` records allocations and the spawn.
function launch(platform, stopStatus = 0, { ports = [], probe = {}, env = {} } = {}) {
    const host = Object.assign(new EventEmitter(), { pid: 12345, stdout: new EventEmitter() });
    const signals = new EventEmitter();
    const operations = [];
    const timers = new Set();
    probe.allocations = [];
    probe.spawned = undefined;
    let port;
    let listening = false;
    const server = {
        listen(requested, _address, start) {
            // Like Node, refuse a second listen until the first listener is closed.
            if (listening) throw new Error('ERR_SERVER_ALREADY_LISTEN');
            listening = true;
            port = ports[probe.allocations.length] ?? 19000;
            probe.allocations.push(requested);
            start();
        },
        address: () => ({ port }),
        close(callback) {
            listening = false;
            operations.push('close');
            callback?.();
        },
    };
    const modules = {
        'node:path': path,
        'node:http': { createServer: () => server },
        'node:readline': { createInterface: () => host.stdout },
        'node:child_process': {
            spawn(_file, args, options) {
                host.detached = options.detached;
                probe.spawned = { args, env: options.env };
                return host;
            },
            spawnSync(file, args) {
                operations.push([path.basename(file), ...args]);
                return { status: Array.isArray(stopStatus) ? stopStatus.shift() : stopStatus };
            },
        },
    };
    Object.assign(signals, {
        platform, env: { SystemRoot: 'C:\\Windows', ...env },
        kill: (pid, signal) => operations.push([pid, signal]),
    });
    runInNewContext(launcher, {
        __dirname, process: signals, require: name => modules[name],
        setTimeout(callback) { timers.add(callback); return callback; },
        clearTimeout(callback) { timers.delete(callback); },
    });
    function expire() {
        for (const callback of [...timers]) {
            timers.delete(callback);
            callback();
        }
    }
    return { host, signals, operations, expire };
}

for (const platform of ['linux', 'win32']) {
    test(`${platform}: launcher termination stops only the Functions tree before closing the stub`, () => {
        const { host, signals, operations } = launch(platform);
        signals.emit('SIGTERM');
        signals.emit('SIGINT');
        if (platform === 'win32') {
            assert.deepEqual(operations, [['taskkill.exe', '/PID', String(host.pid), '/T', '/F']]);
        } else {
            assert.equal(host.detached, true);
            assert.deepEqual(operations, [[-host.pid, 'SIGTERM']]);
        }
        host.emit('exit', null);
        assert.equal(operations.length, 1);
        host.emit('close', null);
        assert.equal(operations.at(-1), 'close');
    });
}

test('normal host exit retains its status and never targets a departed Windows PID', () => {
    const { host, signals, operations } = launch('win32');
    host.emit('exit', 2);
    signals.emit('SIGTERM');
    host.emit('close', 2);
    assert.deepEqual(operations, ['close']);
    assert.equal(signals.exitCode, 2);
});

test('a failed Windows stop retries once, never after host exit', () => {
    const { host, signals, operations, expire } = launch('win32', 1);
    signals.emit('SIGTERM');
    expire();
    expire();
    assert.equal(operations.length, 2);
    assert.deepEqual(operations[1], operations[0]);
    host.emit('exit', 1);
    assert.equal(signals.listenerCount('SIGINT'), 0);
    signals.emit('SIGINT');
    expire();
    assert.equal(operations.length, 2);
});

test('POSIX hangup stops the process group, including an unresponsive worker', () => {
    const { host, signals, operations, expire } = launch('linux');
    signals.emit('SIGHUP');
    host.emit('exit', 0);
    expire();
    host.emit('close', 0);
    assert.deepEqual(operations, [[-host.pid, 'SIGTERM'], [-host.pid, 'SIGKILL'], 'close']);
});

test('closing redirected host output does not abandon a POSIX worker during shutdown', () => {
    const { host, signals, operations, expire } = launch('linux');
    signals.emit('SIGINT');
    host.emit('exit', 0);
    host.emit('close', 0);
    expire();
    assert.deepEqual(operations, [[-host.pid, 'SIGTERM'], [-host.pid, 'SIGKILL'], 'close']);
});

test('an independent POSIX host exit stops any remaining workers without a launcher signal', () => {
    const { host, signals, operations, expire } = launch('linux');
    host.emit('exit', 2);
    assert.deepEqual(operations, [[-host.pid, 'SIGTERM']]);
    expire();
    host.emit('close', 2);
    assert.deepEqual(operations, [[-host.pid, 'SIGTERM'], [-host.pid, 'SIGKILL'], 'close']);
    assert.equal(signals.exitCode, 2);
});

test('a partial Windows stop cannot block Ctrl+C or retry a departed PID', () => {
    const { host, signals, operations, expire } = launch('win32', 1);
    signals.emit('SIGINT');
    host.emit('exit', 1);
    expire();
    assert.equal(signals.listenerCount('SIGINT'), 0);
    assert.equal(operations.length, 1);
    host.emit('close', 1);
});

test('POSIX launcher exit attempts synchronous cleanup only while the group is owned', () => {
    const { host, signals, operations, expire } = launch('linux');
    signals.emit('exit', 1);
    // Simulate a child ignoring SIGTERM. No timers run after the exit event.
    assert.deepEqual(operations, [[-host.pid, 'SIGTERM'], [-host.pid, 'SIGKILL']]);
    host.emit('exit', 0);
    host.emit('close', 0);
    const beforeExit = operations.length;
    signals.emit('exit', 0);
    expire();
    assert.equal(operations.length, beforeExit);
});

test('Windows launcher exit makes one synchronous stop only while the host is owned', () => {
    const { host, signals, operations, expire } = launch('win32', 1);
    signals.emit('exit', 1);
    assert.deepEqual(operations, [['taskkill.exe', '/PID', String(host.pid), '/T', '/F']]);
    host.emit('exit', 0);
    host.emit('close', 0);
    const beforeExit = operations.length;
    signals.emit('exit', 0);
    expire();
    assert.equal(operations.length, beforeExit);
});

test('POSIX launcher exit completes a pending shutdown without waiting for timers', () => {
    const { host, signals, operations } = launch('linux');
    signals.emit('SIGTERM');
    signals.emit('exit', 1);
    assert.deepEqual(operations, [[-host.pid, 'SIGTERM'], [-host.pid, 'SIGKILL']]);
});

test('Windows launcher exit completes a pending stop retry without waiting for timers', () => {
    const { host, signals, operations, expire } = launch('win32', 1);
    const stop = ['taskkill.exe', '/PID', String(host.pid), '/T', '/F'];
    signals.emit('SIGINT');
    signals.emit('exit', 1);
    assert.deepEqual(operations, [stop, stop]);
    expire();
    assert.equal(operations.length, 2);
});

for (const [outcome, finalStatus] of [['succeeds', 0], ['fails', 1]]) {
    test(`Windows launcher exit makes one final stop after a spent retry (final stop ${outcome})`, () => {
        const { host, signals, operations, expire } = launch('win32', [1, 1, finalStatus, 1]);
        const stop = ['taskkill.exe', '/PID', String(host.pid), '/T', '/F'];
        signals.emit('SIGINT');
        expire();
        signals.emit('exit', 1);
        assert.deepEqual(operations, [stop, stop, stop]);
    });
}

for (const [stopped, statuses] of [['first stop succeeded', [0]], ['retry succeeded', [1, 0]]]) {
    test(`Windows launcher exit makes no stop when none is owed (${stopped})`, () => {
        const { signals, operations, expire } = launch('win32', statuses);
        signals.emit('SIGINT');
        expire();
        const beforeExit = operations.length;
        signals.emit('exit', 1);
        assert.equal(operations.length, beforeExit);
    });
}

for (const platform of ['linux', 'win32']) {
    test(`${platform}: a closed host leaves no launcher signal or exit hooks`, () => {
        const { host, signals, operations } = launch(platform);
        host.emit('exit', 0);
        host.emit('close', 0);
        for (const event of ['SIGINT', 'SIGTERM', 'SIGHUP', 'exit']) assert.equal(signals.listenerCount(event), 0, event);
        const beforeExit = operations.length;
        signals.emit('exit', 0);
        assert.equal(operations.length, beforeExit);
    });
}

// A configured (non-default) Functions port that also lies in the OS ephemeral range.
const customFunctions = { FunctionsHost__BaseUrl: 'https://127.0.0.1:49200' };

test('a stub port that collides with the Functions port is released and reallocated once', () => {
    const probe = {};
    const { operations } = launch('linux', 0, { ports: [49200, 19001], probe, env: customFunctions });
    assert.deepEqual(probe.allocations, [0, 0]);
    assert.deepEqual(operations, ['close']);
    const { args, env } = probe.spawned;
    assert.equal(args[args.indexOf('--port') + 1], '49200');
    assert.equal(env.Ai__Providers__Ollama__BaseUrl, 'http://127.0.0.1:19001');
});

test('a repeated Functions port collision aborts before the Functions host is spawned', () => {
    const probe = {};
    assert.throws(() => launch('win32', 0, { ports: [49200, 49200], probe, env: customFunctions }),
        /could not obtain a separate loopback port/);
    assert.deepEqual(probe.allocations, [0, 0]);
    assert.equal(probe.spawned, undefined);
});

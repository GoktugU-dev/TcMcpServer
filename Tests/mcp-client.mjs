import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

// Build Release first. Set TCMCP_SERVER_DLL to use a Release build outside the checkout.
const server = process.env.TCMCP_SERVER_DLL
    ? resolve(process.env.TCMCP_SERVER_DLL)
    : fileURLToPath(new URL('../bin/Release/net10.0-windows/TcMcpServer.dll', import.meta.url));

export async function withServer(t, overrides, checks) {
    const child = spawn('dotnet', [server], {
        env: {
            ...process.env,
            TCMCP_READ_ONLY: '',
            TCMCP_RUNTIME_WRITE_TARGET: '',
            TCMCP_RUNTIME_WRITE_TOOLS: '',
            ...overrides
        },
        stdio: ['pipe', 'pipe', 'inherit'],
        signal: t.signal
    });
    const closed = new Promise(resolveClose => {
        child.once('close', (code, signal) => resolveClose(code ?? signal));
    });
    let failure;
    child.on('error', error => { failure = error; });
    child.stdin.on('error', error => { failure ??= error; });
    const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    let id = 0;

    function send(message) {
        child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...message }) + '\n');
    }

    async function request(method, params) {
        const currentId = ++id;
        send({ id: currentId, method, params });
        const line = await lines.next();
        if (line.done) {
            const status = await closed;
            throw new Error(`The MCP server closed stdout (exit status: ${status}).`, { cause: failure });
        }
        const reply = JSON.parse(line.value);
        assert.equal(reply.id, currentId);
        return reply;
    }

    let status;
    try {
        const initialized = await request('initialize', {
            protocolVersion: '2025-11-25', capabilities: {}, clientInfo: { name: 'distribution-tests', version: '1' }
        });
        assert.ok(initialized.result, initialized.error?.message);
        send({ method: 'notifications/initialized', params: {} });
        await checks(request);
    } finally {
        child.stdin.end();
        status = await closed;
    }
    assert.equal(status, 0, 'The MCP server should exit normally after stdin closes.');
}

import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { access, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

// Build Release first. Set TCMCP_SERVER_DLL to use a Release build outside the checkout.
const defaultServer = new URL('../bin/Release/net10.0-windows/TcMcpServer.dll', import.meta.url);
const server = process.env.TCMCP_SERVER_DLL
    ? resolve(process.env.TCMCP_SERVER_DLL)
    : fileURLToPath(defaultServer);

test('PLC item discovery and removal preserve shared sources', { timeout: 15000 }, async (t) => {
    await access(server);
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-items-'));
    const projectDirectory = join(directory, 'PLC');
    const project = join(projectDirectory, 'Sample.plcproj');
    const localSource = join(projectDirectory, 'Main.TcPOU');
    const linkedSource = join(projectDirectory, 'Linked.TcGVL');
    const sharedSource = join(directory, 'Shared.TcGVL');
    const sourceContent = '<TcPlcObject/>';
    let child;
    let closed;

    try {
        await mkdir(projectDirectory);
        await Promise.all([localSource, linkedSource, sharedSource].map(file => writeFile(file, sourceContent)));
        await writeFile(project, `<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <ItemGroup>
    <Compile Include="Main.TcPOU" />
    <Compile Include="./Main.TcPOU" />
    <Compile Include="Linked.TcGVL"><Link>Shared/Linked.TcGVL</Link></Compile>
    <Compile Include="../Shared.TcGVL" />
  </ItemGroup>
</Project>`);

        child = spawn('dotnet', [server], { stdio: ['pipe', 'pipe', 'inherit'], signal: t.signal });
        closed = new Promise(resolveClose => child.once('close', resolveClose));
        let processError;
        child.on('error', error => { processError = error; });
        const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
        let id = 0;

        function send(message) {
            child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...message }) + '\n');
        }

        async function request(method, params) {
            const requestId = ++id;
            send({ id: requestId, method, params });
            const line = await lines.next();
            if (line.done) throw processError ?? new Error('The MCP server closed stdout.');
            const response = JSON.parse(line.value);
            assert.equal(response.id, requestId);
            assert.equal(response.error, undefined);
            return response.result;
        }

        async function call(name, arguments_) {
            const response = await request('tools/call', { name, arguments: arguments_ });
            assert.ok(!response.isError, response.content[0].text);
            const result = JSON.parse(response.content[0].text);
            assert.ok(result.Success, result.ErrorMessage);
            return result;
        }

        await request('initialize', {
            protocolVersion: '2025-11-25',
            capabilities: {},
            clientInfo: { name: 'plc-item-tests', version: '1' }
        });
        send({ method: 'notifications/initialized', params: {} });

        const arguments_ = { plcProjectPath: project };
        const catalog = await call('plc_list_items', arguments_);
        assert.deepEqual(catalog.Items, [
            { Name: 'Shared', ItemType: 'GVL', RelativePath: join('..', 'Shared.TcGVL') },
            { Name: 'Linked', ItemType: 'GVL', RelativePath: 'Linked.TcGVL' },
            { Name: 'Main', ItemType: 'POU', RelativePath: 'Main.TcPOU' }
        ]);

        for (const itemName of ['Main', 'Linked', 'Shared']) {
            await call('plc_delete_item', { ...arguments_, itemName });
        }
        await assert.rejects(access(localSource), { code: 'ENOENT' });
        assert.equal(await readFile(linkedSource, 'utf8'), sourceContent);
        assert.equal(await readFile(sharedSource, 'utf8'), sourceContent);
        assert.deepEqual((await call('plc_list_items', arguments_)).Items, []);
    } finally {
        child?.stdin.end();
        await closed;
        await rm(directory, { recursive: true, force: true });
    }
});

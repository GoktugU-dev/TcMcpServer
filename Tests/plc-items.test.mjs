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

async function connectToServer(t) {
    await access(server);
    const child = spawn('dotnet', [server], { stdio: ['pipe', 'pipe', 'inherit'], signal: t.signal });
    const closed = new Promise(resolveClose => child.once('close', resolveClose));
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
    return { call, async close() { child.stdin.end(); await closed; } };
}

test('PLC item discovery and removal preserve shared sources', { timeout: 15000 }, async (t) => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-items-'));
    const projectDirectory = join(directory, 'PLC');
    const project = join(projectDirectory, 'Sample.plcproj');
    const localSource = join(projectDirectory, 'Main.TcPOU');
    const linkedSource = join(projectDirectory, 'Linked.TcGVL');
    const sharedSource = join(directory, 'Shared.TcGVL');
    const sourceContent = '<TcPlcObject/>';
    let client;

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

        client = await connectToServer(t);
        const { call } = client;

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
        await client?.close();
        await rm(directory, { recursive: true, force: true });
    }
});

test('PLC folders use native XAE nesting and migrate existing member paths', { timeout: 15000 }, async (t) => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-folders-'));
    const project = join(directory, 'Sample.plcproj');
    const source = join(directory, 'FB_Events.TcPOU');
    const owner = { plcProjectPath: project, pouName: 'FB_Events' };
    const alarmPath = 'Methods\\Public\\Alarms\\';
    let client;

    try {
        await writeFile(project, '<Project><ItemGroup><Compile Include="FB_Events.TcPOU" /></ItemGroup></Project>');
        await writeFile(source, String.raw`<TcPlcObject Version="1.1.0.1">
  <POU Name="FB_Events">
    <Declaration><![CDATA[FUNCTION_BLOCK FB_Events]]></Declaration>
    <Implementation><ST><![CDATA[]]></ST></Implementation>
    <Folder Name="Methods" Id="{10000000-0000-0000-0000-000000000001}" />
    <Folder Name="Alarms" Id="{10000000-0000-0000-0000-000000000003}" FolderPath="Methods\Public\" />
    <Folder Name="Public" Id="{10000000-0000-0000-0000-000000000002}" FolderPath="Methods\" />
    <Method Name="ClearAlarm" Id="{10000000-0000-0000-0000-000000000004}" FolderPath="Methods\Public\Alarms\">
      <Declaration><![CDATA[METHOD PUBLIC ClearAlarm]]></Declaration>
      <Implementation><ST><![CDATA[]]></ST></Implementation>
    </Method>
  </POU>
</TcPlcObject>`);
        client = await connectToServer(t);
        const { call } = client;

        await call('plc_add_pou_folder', { ...owner, folderName: 'Methods' });
        let xml = await readFile(source, 'utf8');
        assert.match(xml, /<Folder Name="Methods" Id="\{10000000-0000-0000-0000-000000000001\}">\s*<Folder Name="Public" Id="\{10000000-0000-0000-0000-000000000002\}">\s*<Folder Name="Alarms" Id="\{10000000-0000-0000-0000-000000000003\}"\s*\/>\s*<\/Folder>\s*<\/Folder>/);
        assert.ok(xml.includes('Name="ClearAlarm" Id="{10000000-0000-0000-0000-000000000004}" FolderPath="' + alarmPath + '"'));
        assert.doesNotMatch(xml, /<Folder[^>]*FolderPath=/);

        await call('plc_set_method', {
            ...owner,
            methodName: 'Audit',
            declaration: 'METHOD PUBLIC Audit',
            implementation: '',
            folder: 'methods/public/Messages'
        });
        xml = await readFile(source, 'utf8');
        assert.match(xml, /<Folder Name="Public"[^>]*>\s*<Folder Name="Alarms"[^>]*\/>\s*<Folder Name="Messages"[^>]*\/>\s*<\/Folder>/);
        assert.ok(xml.includes('FolderPath="Methods\\Public\\Messages\\"'));

        await call('plc_set_item_folder', { ...owner, itemName: 'Audit', folder: 'Methods/Internal' });
        await call('plc_delete_pou_folder', { ...owner, folderName: 'Methods/Public', recursive: false });
        xml = await readFile(source, 'utf8');
        assert.match(xml, /<Method Name="ClearAlarm" Id="\{10000000-0000-0000-0000-000000000004\}">/);
        assert.match(xml, /\n    <Folder Name="Alarms" Id=/);
        assert.doesNotMatch(xml, /<Folder Name="Public"/);

        await call('plc_set_item_folder', { ...owner, itemName: 'ClearAlarm', folder: 'Methods/Internal/Slots' });
        await call('plc_set_item_folder', { ...owner, itemName: 'Audit' });
        await call('plc_delete_pou_folder', { ...owner, folderName: 'Methods/Internal', recursive: true });
        xml = await readFile(source, 'utf8');
        assert.match(xml, /<Method Name="Audit" Id="[^"]+">/);
        assert.doesNotMatch(xml, /Name="(?:Internal|Slots|ClearAlarm)"/);
    } finally {
        await client?.close();
        await rm(directory, { recursive: true, force: true });
    }
});

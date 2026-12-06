import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const server = process.env.TCMCP_SERVER_DLL
    ? resolve(process.env.TCMCP_SERVER_DLL)
    : fileURLToPath(new URL('../bin/Release/net10.0-windows/TcMcpServer.dll', import.meta.url));

async function withServer(t, overrides, checks) {
    const child = spawn('dotnet', [server], {
        env: { ...process.env, TCMCP_RUNTIME_WRITE_TARGET: '', TCMCP_RUNTIME_WRITE_TOOLS: '', ...overrides },
        stdio: ['pipe', 'pipe', 'inherit'],
        signal: t.signal
    });
    const closed = new Promise(resolveClose => child.once('close', resolveClose));
    let failure;
    child.on('error', error => { failure = error; });
    const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    let id = 0;

    function send(message) {
        child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...message }) + '\n');
    }

    async function request(method, params) {
        const currentId = ++id;
        send({ id: currentId, method, params });
        const line = await lines.next();
        if (line.done) throw failure ?? new Error('The MCP server closed stdout.');
        const reply = JSON.parse(line.value);
        assert.equal(reply.id, currentId);
        return reply;
    }

    try {
        const initialized = await request('initialize', {
            protocolVersion: '2025-11-25', capabilities: {}, clientInfo: { name: 'distribution-tests', version: '1' }
        });
        assert.ok(initialized.result, initialized.error?.message);
        send({ method: 'notifications/initialized', params: {} });
        await checks(request);
    } finally {
        child.stdin.end();
        await closed;
    }
}

function errorText(reply) {
    if (reply.error) return reply.error.message;
    assert.equal(reply.result?.isError, true, JSON.stringify(reply));
    return reply.result.content[0].text;
}

test('runtime writes are hidden and rejected in a default session', { timeout: 15000 }, async t => {
    await withServer(t, {}, async request => {
        const { tools } = (await request('tools/list', {})).result;
        const names = new Set(tools.map(tool => tool.name));
        assert.ok(names.has('ads_read_symbol'));
        for (const tool of [
            'ads_set_state', 'ads_write_symbol', 'ads_write_symbols_multi',
            'ads_write_coe_sdo', 'plc_start', 'plc_stop', 'plc_reset', 'nc_reset_axis',
            'twincat_activate_config', 'plc_online_change', 'twincat_create_boot_project'
        ]) {
            assert.equal(names.has(tool), false, tool);
            const response = await request('tools/call', { name: tool, arguments: {} });
            assert.match(errorText(response), /disabled/i);
        }
    });
});

test('a runtime session enables a named tool and rejects missing or different ADS targets', { timeout: 15000 }, async t => {
    await withServer(t, {
        TCMCP_RUNTIME_WRITE_TARGET: '192.0.2.1.1.1',
        TCMCP_RUNTIME_WRITE_TOOLS: 'ads_write_symbol'
    }, async request => {
        const { tools } = (await request('tools/list', {})).result;
        assert.ok(tools.some(tool => tool.name === 'ads_write_symbol'));
        assert.ok(tools.every(tool => tool.name !== 'twincat_activate_config' && tool.name !== 'plc_stop'));
        for (const target of [undefined, '192.0.2.2.1.1', '0.0.0.0.0.0']) {
            const response = await request('tools/call', {
                name: 'ads_write_symbol',
                arguments: { symbolName: 'Test', value: false, amsNetId: target }
            });
            assert.match(errorText(response), /authorized AMS NetId/i);
        }
    });
});

test('installed HMI templates produce consistent project IDs and no reused certificates', { timeout: 15000 }, async t => {
    const root = await mkdtemp(join(tmpdir(), 'tcmcp-hmi-tests-'));
    const engineering = join(root, 'Engineering');
    const feed = join(root, 'Feed');
    const sample = 'SignalLamp';
    const configRelative = join('Server', 'TcHmiSrv', 'TcHmiSrv.Config.default.json');
    try {
        await mkdir(feed);
        for (const [name, version] of [['Controls', '14.8.3'], ['Framework', '14.6.3'], ['Functions', '14.6.2'], ['Server.Engineering', '24.0.7']]) {
            await writeFile(join(feed, 'Beckhoff.TwinCAT.HMI.' + name + '.' + version + '.nupkg'), '');
        }

        const templates = join(engineering, 'Templates', 'ProjectTemplates', 'Vs17');
        for (const [directory, manifestName, projectName] of [
            [join(templates, 'StarterPrj_PackagesConfig'), 'StarterPrj.vstemplate', 'StarterPrj.hmiproj'],
            [join(templates, 'Framework', 'FrameworkPrj_PackagesConfig'), 'FrameworkPrj.vstemplate', 'Template.hmiextproj']
        ]) {
            await mkdir(directory, { recursive: true });
            await writeFile(join(directory, manifestName), [
                '<VSTemplate xmlns="http://schemas.microsoft.com/developer/vstemplate/2005"><TemplateContent>',
                '<Project File="' + projectName + '">',
                '<ProjectItem TargetFileName="Properties\\tchmiconfig.json">config.json</ProjectItem>',
                '<ProjectItem TargetFileName="Properties\\tchmi.framework.Schema.json">schema.json</ProjectItem>',
                '<ProjectItem TargetFileName="Server\\TcHmiSrv\\TcHmiSrv.Config.default.json">server.json</ProjectItem>',
                '<ProjectItem ReplaceParameters="true" TargetFileName="$safeprojectname$Control\\Source.ts">source.ts</ProjectItem>',
                '</Project></TemplateContent></VSTemplate>'
            ].join(''));
            await writeFile(join(directory, projectName),
                '<Project><Import Project="$Configuration_RelativePath_To_Packages$packages\\TS.props" />'
                + '<PropertyGroup><ProjectGuid>$guid1$</ProjectGuid></PropertyGroup></Project>');
            await writeFile(join(directory, 'config.json'), '{}');
            await writeFile(join(directory, 'schema.json'), '{}');
            await writeFile(join(directory, 'source.ts'), 'class $safeprojectname$Control {}');
            await writeFile(join(directory, 'server.json'),
                JSON.stringify({ SELFSIGNEDROOTCAKEY: 'fixture', SELFSIGNEDROOTCA: 'fixture', KEY: 'fixture' }));
        }

        await withServer(t, { TCMCP_HMI_ENGINEERING_DIR: engineering, TCMCP_HMI_NUGET_DIR: feed }, async request => {
            const args = { destinationFolder: root, solutionName: 'Example', sampleControlName: sample };
            const call = await request('tools/call', { name: 'twincat_create_hmi_solution', arguments: args });
            const result = JSON.parse(call.result.content[0].text);
            assert.equal(result.Success, true, result.Message);
            const generated = JSON.parse(result.Details);
            const app = await readFile(generated.hmiProjectPath, 'utf8');
            const control = await readFile(generated.controlProjectPath, 'utf8');
            const sln = await readFile(generated.solutionPath, 'utf8');
            assert.ok(app.toLowerCase().includes(generated.hmiGuid.toLowerCase()));
            assert.ok(app.toLowerCase().includes(generated.controlGuid.toLowerCase()));
            assert.ok(control.toLowerCase().includes(generated.controlGuid.toLowerCase()));
            assert.ok(sln.toLowerCase().includes(generated.hmiGuid.toLowerCase()));
            assert.ok(sln.toLowerCase().includes(generated.controlGuid.toLowerCase()));
            assert.ok(app.includes('..\\packages\\TS.props'));
            const appDirectory = dirname(generated.hmiProjectPath);
            for (const project of [appDirectory, dirname(generated.controlProjectPath)]) {
                const configuration = JSON.parse(await readFile(join(project, configRelative), 'utf8'));
                for (const field of ['KEY', 'SELFSIGNEDROOTCA', 'SELFSIGNEDROOTCAKEY'])
                    assert.equal(Object.hasOwn(configuration, field), false);
                assert.ok(configuration.ENDPOINTS.every(url => new URL(url).hostname === '127.0.0.1'));
            }
            const configuration = JSON.parse(await readFile(join(appDirectory, configRelative), 'utf8'));
            assert.ok(configuration.VIRTUALDIRECTORIES['/Example.Controls']);
            const source = await readFile(join(dirname(generated.controlProjectPath), sample, 'Source.ts'), 'utf8');
            assert.equal(source, 'class SignalLamp {}');
            const repeat = await request('tools/call', { name: 'twincat_create_hmi_solution', arguments: args });
            assert.equal(JSON.parse(repeat.result.content[0].text).Success, false);
        });
    } finally {
        await rm(root, { recursive: true, force: true });
    }
});

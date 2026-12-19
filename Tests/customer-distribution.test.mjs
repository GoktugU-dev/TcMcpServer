import assert from 'node:assert/strict';
import { access, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { withServer } from './mcp-client.mjs';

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
        assert.ok(names.has('plc_add_pou'));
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
        TCMCP_READ_ONLY: '0',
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

test('read-only sessions expose only PLC file inspection and ADS diagnostics', { timeout: 15000 }, async t => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-read-only-'));
    const project = join(directory, 'Sample.plcproj');
    const source = join(directory, 'Main.TcPOU');
    const projectContent = '<Project><ItemGroup><Compile Include="Main.TcPOU" /></ItemGroup></Project>';
    const sourceContent = '<TcPlcObject/>';
    const snapshotPath = join(directory, 'snapshot.json');
    const writeTarget = '192.0.2.1.1.1';

    try {
        await writeFile(project, projectContent);
        await writeFile(source, sourceContent);
        await withServer(t, {
            TCMCP_READ_ONLY: '1',
            TCMCP_RUNTIME_WRITE_TARGET: writeTarget,
            TCMCP_RUNTIME_WRITE_TOOLS: 'ads_write_symbol,twincat_activate_config'
        }, async request => {
            const { tools } = (await request('tools/list', {})).result;
            assert.deepEqual(tools.map(tool => tool.name).sort(), [
                'ads_browse_symbols', 'ads_get_state', 'ads_read_coe_sdo', 'ads_read_symbol',
                'ads_read_symbols_multi', 'ads_watch_symbols', 'nc_get_axis_state',
                'plc_diff_source', 'plc_find_references', 'plc_lint_project', 'plc_list_items',
                'plc_list_libraries', 'plc_read_source', 'twincat_get_ethercat_slave_crc_counters',
                'twincat_get_ethercat_slave_state', 'twincat_get_system_info', 'twincat_get_system_realtime_info'
            ]);

            const catalog = await request('tools/call', {
                name: 'plc_list_items', arguments: { plcProjectPath: project }
            });
            const { Success, Items } = JSON.parse(catalog.result.content[0].text);
            assert.equal(Success, true);
            assert.deepEqual(Items, [{ Name: 'Main', ItemType: 'POU', RelativePath: 'Main.TcPOU' }]);

            const read = await request('tools/call', {
                name: 'ads_read_coe_sdo', arguments: { index: -1, subIndex: 0, amsNetId: writeTarget, port: 1 }
            });
            const diagnostic = JSON.parse(read.result.content[0].text);
            assert.equal(diagnostic.Success, false);
            assert.match(diagnostic.ErrorMessage, /index/i);

            for (const [name, arguments_] of [
                ['ads_write_symbol', { symbolName: 'Main.Test', value: true, amsNetId: writeTarget }],
                ['ads_snapshot_symbols', { symbolNames: ['Main.Test'], outputPath: snapshotPath }],
                ['plc_delete_item', { plcProjectPath: project, itemName: 'Main' }],
                ['twincat_activate_config', {}],
                ['twincat_archive_solution', {}],
                ['twincat_compare_projects', {}],
                ['twincat_get_target_net_id', {}],
                ['twincat_list_routes', {}],
                ['twincat_open_solution', {}],
                ['twincat_read_safe_signature', {}]
            ]) {
                const reply = await request('tools/call', { name, arguments: arguments_ });
                assert.match(errorText(reply), /disabled in a read-only server session/i, name);
            }
            assert.equal(await readFile(project, 'utf8'), projectContent);
            assert.equal(await readFile(source, 'utf8'), sourceContent);
            await assert.rejects(readFile(snapshotPath), { code: 'ENOENT' });
        });
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test('invalid read-only settings prevent MCP startup', { timeout: 15000 }, async t => {
    await assert.rejects(withServer(t, { TCMCP_READ_ONLY: 'invalid' }, () => {
        assert.fail('The MCP server accepted an invalid read-only setting.');
    }), /closed stdout \(exit status: 2\)/);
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

            const starterManifest = join(templates, 'StarterPrj_PackagesConfig', 'StarterPrj.vstemplate');
            const manifest = await readFile(starterManifest, 'utf8');
            const outsideItem = String.raw`<ProjectItem TargetFileName="..\..\outside.txt">source.ts</ProjectItem>`;
            await writeFile(starterManifest, manifest.replace('</Project>', outsideItem + '</Project>'));
            const solutionName = 'OutsidePath';
            const outside = await request('tools/call', {
                name: 'twincat_create_hmi_solution', arguments: { ...args, solutionName }
            });
            const rejected = JSON.parse(outside.result.content[0].text);
            assert.equal(rejected.Success, false);
            assert.match(rejected.Message, /outside its project directory/i);
            await assert.rejects(access(join(root, 'outside.txt')), { code: 'ENOENT' });
            await assert.rejects(access(join(root, solutionName)), { code: 'ENOENT' });
        });
    } finally {
        await rm(root, { recursive: true, force: true });
    }
});

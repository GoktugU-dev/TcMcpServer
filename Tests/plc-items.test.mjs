import assert from 'node:assert/strict';
import { access, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { withServer } from './mcp-client.mjs';

function withPlcServer(t, checks) {
    return withServer(t, {}, async request => {
        async function call(name, arguments_, expectSuccess = true) {
            const reply = await request('tools/call', { name, arguments: arguments_ });
            assert.equal(reply.error, undefined);
            const response = reply.result;
            assert.ok(!response.isError, response.content[0].text);
            const result = JSON.parse(response.content[0].text);
            assert.equal(result.Success, expectSuccess, result.ErrorMessage);
            return result;
        }
        await checks(call);
    });
}

test('PLC item discovery and removal preserve shared sources', { timeout: 15000 }, async (t) => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-items-'));
    const projectDirectory = join(directory, 'PLC');
    const project = join(projectDirectory, 'Sample.plcproj');
    const localSource = join(projectDirectory, 'Main.TcPOU');
    const linkedSource = join(projectDirectory, 'Linked.TcGVL');
    const sharedSource = join(directory, 'Shared.TcGVL');
    const sourceContent = '<TcPlcObject/>';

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

        await withPlcServer(t, async call => {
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
        });
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test('PLC folders use native XAE nesting and migrate existing member paths', { timeout: 15000 }, async (t) => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-folders-'));
    const project = join(directory, 'Sample.plcproj');
    const source = join(directory, 'FB_Events.TcPOU');
    const owner = { plcProjectPath: project, pouName: 'FB_Events' };
    const alarmPath = 'Methods\\Public\\Alarms\\';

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
        await withPlcServer(t, async call => {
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
        });
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test('PLC reference search includes member declarations and Structured Text', { timeout: 15000 }, async (t) => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-references-'));
    const project = join(directory, 'Sample.plcproj');
    try {
        await writeFile(project, '<Project><ItemGroup><Compile Include="MAIN.TcPOU" /><Compile Include="IStatus.TcIO" /></ItemGroup></Project>');
        await writeFile(join(directory, 'MAIN.TcPOU'), `<TcPlcObject><POU Name="MAIN">
    <Declaration><![CDATA[PROGRAM MAIN
    VAR Signal : BOOL; END_VAR]]></Declaration>
    <Implementation><ST><![CDATA[Signal := TRUE;]]></ST></Implementation>
    <Method Name="Observe">
      <Declaration><![CDATA[METHOD Observe
      VAR_INPUT Signal : BOOL; END_VAR]]></Declaration>
      <Implementation><ST><![CDATA[SignalBuffer := signal;]]></ST></Implementation>
    </Method>
    <Property Name="Status">
      <Declaration><![CDATA[PROPERTY Status : Signal]]></Declaration>
      <Get Name="Get">
        <Declaration><![CDATA[VAR Cached : Signal; END_VAR]]></Declaration>
        <Implementation><ST><![CDATA[Status := Signal;]]></ST></Implementation>
      </Get>
      <Set Name="Set"><Implementation><ST><![CDATA[SignalBuffer := Status;]]></ST></Implementation></Set>
    </Property>
    <Action Name="Notify"><Implementation><ST><![CDATA[Signal := FALSE;]]></ST></Implementation></Action>
</POU></TcPlcObject>`);
        await writeFile(join(directory, 'IStatus.TcIO'), `<TcPlcObject><Itf Name="IStatus">
    <Declaration><![CDATA[INTERFACE IStatus]]></Declaration>
    <Method Name="Read"><Declaration><![CDATA[METHOD Read : Signal]]></Declaration></Method>
</Itf></TcPlcObject>`);

        await withPlcServer(t, async call => {
            const search = { plcProjectPath: project, identifier: 'Signal' };
            const { Matches, TotalMatches } = await call('plc_find_references', search);
            assert.equal(TotalMatches, 9);
            assert.deepEqual(Matches.map(({ ItemType, Section, LineNumber }) => [ItemType, Section, LineNumber]), [
                ['POU', 'Declaration', 2],
                ['POU', 'Method:Observe Declaration', 2],
                ['POU', 'Property:Status Declaration', 1],
                ['POU', 'Property:Status/Get Declaration', 1],
                ['POU', 'Implementation', 1],
                ['POU', 'Method:Observe', 1],
                ['POU', 'Property:Status/Get', 1],
                ['POU', 'Action:Notify', 1],
                ['Interface', 'Method:Read Declaration', 1]
            ]);
            const partial = await call('plc_find_references', { ...search, matchWholeWord: false });
            assert.equal(partial.TotalMatches, 10);
            assert.ok(partial.Matches.some(match => match.Section === 'Property:Status/Set'));
        });
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test('PLC method updates fill missing source fields and preserve non-ST implementations', { timeout: 15000 }, async (t) => {
    const directory = await mkdtemp(join(tmpdir(), 'tcmcp-methods-'));
    const project = join(directory, 'Sample.plcproj');
    const source = join(directory, 'MAIN.TcPOU');
    try {
        await writeFile(project, '<Project><ItemGroup><Compile Include="MAIN.TcPOU" /></ItemGroup></Project>');
        await writeFile(source, `<TcPlcObject><POU Name="MAIN">
    <Method Name="Empty" />
    <Method Name="Blank"><Implementation /></Method>
    <Method Name="Graphical"><Implementation><FBD /></Implementation></Method>
</POU></TcPlcObject>`);

        await withPlcServer(t, async call => {
            const owner = { plcProjectPath: project, pouName: 'MAIN' };
            const implementation = 'Signal := TRUE;';
            for (const methodName of ['Empty', 'Blank']) {
                await call('plc_set_method', { ...owner, methodName, declaration: 'METHOD ' + methodName, implementation });
            }
            const xml = await readFile(source, 'utf8');
            assert.match(xml, /<Method Name="Empty">\s*<Declaration><!\[CDATA\[METHOD Empty\]\]><\/Declaration>\s*<Implementation>\s*<ST><!\[CDATA\[Signal := TRUE;\]\]><\/ST>/);
            assert.match(xml, /<Method Name="Blank">\s*<Declaration><!\[CDATA\[METHOD Blank\]\]><\/Declaration>\s*<Implementation>\s*<ST><!\[CDATA\[Signal := TRUE;\]\]><\/ST>/);

            const rejected = await call('plc_set_method', {
                ...owner, methodName: 'Graphical', declaration: 'METHOD Graphical', implementation
            }, false);
            assert.match(rejected.ErrorMessage, /language other than Structured Text/);
            assert.equal(await readFile(source, 'utf8'), xml);
        });
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

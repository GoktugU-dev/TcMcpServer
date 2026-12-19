import assert from 'node:assert/strict';
import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, dirname, join } from 'node:path';
import test from 'node:test';
import { withServer } from './mcp-client.mjs';

function zipEntryNames(zip) {
    // A small ZIP produced by the server has a 22-byte end record and no archive comment.
    const end = zip.length - 22;
    assert.equal(zip.readUInt32LE(end), 0x06054b50);
    const count = zip.readUInt16LE(end + 10);
    let offset = zip.readUInt32LE(end + 16);
    const names = [];

    for (let i = 0; i < count; i++) {
        assert.equal(zip.readUInt32LE(offset), 0x02014b50);
        const nameLength = zip.readUInt16LE(offset + 28);
        const extraLength = zip.readUInt16LE(offset + 30);
        const commentLength = zip.readUInt16LE(offset + 32);
        const nameStart = offset + 46;
        names.push(zip.toString('utf8', nameStart, nameStart + nameLength));
        offset = nameStart + nameLength + extraLength + commentLength;
    }
    assert.equal(offset, end);
    return names.sort();
}

test('solution archives preserve project sources and omit known local and private files', { timeout: 15000 }, async t => {
    const root = await mkdtemp(join(tmpdir(), 'tcmcp-archive-'));
    const included = [
        '.editorconfig', '.gitignore', 'Panel.sln', 'PLC/Project.tsproj', 'PLC/App.plcproj', 'PLC/Main.TcPOU',
        'PLC/Panel.User.TcPOU', 'PLC/Panel.User.tsproj',
        'HMI/Panel.hmiproj', 'HMI/Index.view', 'HMI/Server/TcHmiSrv.Config.default.json', 'HMI/PublicCertificate.cer'
    ];
    const excluded = [
        '.git/config', 'HMI/.GIT', '.git-credentials', '.env', '.ENV.production.local', 'PLC/.env.example',
        'PLC/.env-test/settings.json', 'PLC/service.env', 'HMI/.envrc', 'PLC/.vs/settings.json',
        'HMI/.vscode/settings.json', '.idea/workspace.xml', 'Panel.code-workspace', 'Panel.suo',
        'PLC/Project.tsproj.USER', 'PLC/Project.plcproj.user.local', 'Panel.user.config', 'Panel.userosln', 'HMI/Panel.tclrs',
        'HMI/Panel.tclsp', 'HMI/StaticRoutes.xml', 'HMI/secrets.json', 'HMI/credentials.json',
        'HMI/.ssh/settings.json', 'HMI/id_ed25519', 'HMI/Server/key.pem', 'HMI/Server/identity.PFX',
        'HMI/Server/identity.key', 'HMI/Server/identity.p12', 'PLC/previous.ZIP', 'PLC/previous.tar.gz',
        'PLC/System.tszip', 'PLC/Solution.tnzip', 'PLC/Project.tpzip', 'PLC/_Boot/Generated.TcPOU',
        'PLC/_CompileInfo/build.dat', 'bin/cache.dat', 'obj/cache.dat', 'Thumbs.db'
    ];
    const fixture = 'Synthetic archive fixture\n';

    try {
        for (const relative of [...included, ...excluded]) {
            const path = join(root, relative);
            await mkdir(dirname(path), { recursive: true });
            await writeFile(path, fixture);
        }

        await withServer(t, {}, async request => {
            const listed = await request('tools/list', {});
            const name = 'twincat_archive_solution';
            const tool = listed.result.tools.find(tool => tool.name === name);
            assert.match(tool?.description ?? '', /file contents are not scanned for secrets/i);

            const solutionPath = join(root, 'Panel.sln');
            const explicitOutput = join(root, 'Delivery.zip');
            for (const outputZipPath of [undefined, explicitOutput]) {
                const response = await request('tools/call', { name, arguments: { solutionPath, outputZipPath } });
                assert.ok(response.result && !response.result.isError, JSON.stringify(response));
                const result = JSON.parse(response.result.content[0].text);
                assert.equal(result.Success, true, result.ErrorMessage);
                if (outputZipPath) {
                    assert.equal(result.ArchivePath, outputZipPath);
                } else {
                    assert.equal(dirname(result.ArchivePath), root);
                    assert.match(basename(result.ArchivePath), /^Panel_Archive_\d{8}_\d{6}\.zip$/);
                }

                const zip = await readFile(result.ArchivePath);
                assert.equal(result.FileCount, included.length);
                assert.equal(result.UncompressedSizeBytes, included.length * Buffer.byteLength(fixture));
                assert.equal(result.CompressedSizeBytes, zip.length);
                assert.deepEqual(zipEntryNames(zip), [...included].sort());
            }
        });

        for (const relative of [...included, ...excluded]) {
            assert.equal(await readFile(join(root, relative), 'utf8'), fixture, relative);
        }
    } finally {
        await rm(root, { recursive: true, force: true });
    }
});

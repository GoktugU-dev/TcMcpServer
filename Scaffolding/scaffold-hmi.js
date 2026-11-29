/**
 * TwinCAT HMI & Framework Control Project Scaffolder
 * Generates a Beckhoff TwinCAT HMI solution and its Framework Control project.
 */

const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

function generateGuid() {
    return crypto.randomUUID().toUpperCase();
}

function isBinaryFile(filePath) {
    const binaryExts = ['.woff', '.woff2', '.png', '.jpg', '.jpeg', '.gif', '.ico', '.svgz', '.zip', '.tar', '.gz'];
    const ext = path.extname(filePath).toLowerCase();
    return binaryExts.includes(ext);
}

function validateProjectName(name, label) {
    const reserved = /^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i;
    if (typeof name !== 'string' || !/^[\p{L}\p{N}_][\p{L}\p{N}_ .-]*$/u.test(name) ||
        /[ .]$/.test(name) || reserved.test(name)) {
        throw new Error(label + ' must be a valid project name. Use letters, numbers, underscores, spaces, hyphens, and periods.');
    }
}

function scaffoldHmiSolution(options) {
    const {
        solutionName,
        destinationFolder,
        hmiProjectName = solutionName,
        controlLibName = `${solutionName}.Controls`,
        sampleControlName = null,
        tsVersion = '5.9.2'
    } = options;

    if (!solutionName || typeof destinationFolder !== 'string' || !destinationFolder.trim()) {
        throw new Error('solutionName and destinationFolder are required.');
    }

    validateProjectName(solutionName, 'solutionName');
    validateProjectName(hmiProjectName, 'hmiProjectName');
    validateProjectName(controlLibName, 'controlLibName');
    if (!/^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*$/.test(controlLibName)) {
        throw new Error('controlLibName must contain identifiers separated by periods.');
    }
    if (hmiProjectName.toLowerCase() === controlLibName.toLowerCase()) {
        throw new Error('hmiProjectName and controlLibName must be different.');
    }
    if (typeof tsVersion !== 'string' || !/^\d+(?:\.\d+){1,3}(?:-[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?(?:\+[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?$/.test(tsVersion)) {
        throw new Error('tsVersion must be a TypeScript MSBuild package version.');
    }

    const controlSafeName = controlLibName.replace(/\./g, '_');
    const controlName = sampleControlName ?? `${controlSafeName}Control`;
    validateProjectName(controlName, 'sampleControlName');
    if (!/^[A-Za-z_][A-Za-z0-9_]*$/.test(controlName)) {
        throw new Error('sampleControlName must be an identifier.');
    }
    if (['fonts', 'images', 'properties', 'server', 'themes', 'bin', 'obj', 'packages'].includes(controlName.toLowerCase())) {
        throw new Error('sampleControlName conflicts with a directory in the control project.');
    }

    const solutionGuid = `{${generateGuid()}}`;
    const hmiGuid = `{${generateGuid()}}`;
    const controlGuid = `{${generateGuid()}}`;
    const controlGuidLower = controlGuid.toLowerCase();

    const templateDir = path.resolve(__dirname, 'raw_template');
    if (!fs.existsSync(templateDir)) {
        throw new Error(`Template directory not found at: ${templateDir}`);
    }

    const destination = path.resolve(destinationFolder);
    const outputDir = path.basename(destination).toLowerCase() === solutionName.toLowerCase()
        ? destination
        : path.join(destination, solutionName);
    const existingOutput = fs.lstatSync(outputDir, { throwIfNoEntry: false });
    if (existingOutput && (!existingOutput.isDirectory() || fs.readdirSync(outputDir).length > 0)) {
        throw new Error(`Output path is already in use: ${outputDir}`);
    }

    console.error(`[Scaffold] Creating TwinCAT HMI solution in ${outputDir}`);

    const filenames = new Map([
        ['LabProject.sln', `${solutionName}.sln`],
        ['LabProject', hmiProjectName],
        ['LabProject.hmiproj', `${hmiProjectName}.hmiproj`],
        ['LabProject.Controls', controlLibName],
        ['LabProject.Controls.hmiextproj', `${controlLibName}.hmiextproj`],
        ['LabProject_Controls.nuspec', `${controlSafeName}.nuspec`],
        ['LabProject_ControlsControl', controlName],
        ['LabProject_ControlsControl.ts', `${controlName}.ts`],
        ['LabProject_ControlsControl.js', `${controlName}.js`]
    ]);
    const placeholders = new Map([
        ['LabProject_ControlsControl', controlName],
        ['LabProject.Controls', controlLibName],
        ['LabProject_Controls', controlSafeName],
        ['LabProject', hmiProjectName],
        ['D7F3443B-BB34-478F-8EF8-658D28D69A0E', solutionGuid.slice(1, -1)],
        ['48CE0FEC-9A74-4A0B-A83C-D813D412C1CB', hmiGuid.slice(1, -1)],
        ['0380aba8-d810-4ed0-bcdd-cb427d7bd902', controlGuidLower.slice(1, -1)],
        ['0380ABA8-D810-4ED0-BCDD-CB427D7BD902', controlGuid.slice(1, -1)],
        ['5.9.2', tsVersion],
        ['$Microsoft.TypeScript.MSBuild_VERSION$', tsVersion]
    ]);
    const escapedKeys = [...placeholders.keys()].map(key => key.replace(/[.*+?^$\{\}()|[\]\\]/g, '\\$&'));
    const placeholderPattern = new RegExp(escapedKeys.join('|'), 'g');

    function copyAndProcess(currentSrcDir, currentDestDir) {
        const entries = fs.readdirSync(currentSrcDir, { withFileTypes: true });
        for (const entry of entries) {
            // Skip unwanted artifacts.
            if (['bin', 'obj', 'Packages', '.vs', '.git', '.engineering_servers'].includes(entry.name)) {
                continue;
            }
            if (entry.name.endsWith('.user') || entry.name.endsWith('.suo') || entry.name.endsWith('.cache')) {
                continue;
            }

            const srcItemPath = path.join(currentSrcDir, entry.name);
            const destItemPath = path.join(currentDestDir, filenames.get(entry.name) ?? entry.name);
            if (entry.isDirectory()) {
                fs.mkdirSync(destItemPath);
                copyAndProcess(srcItemPath, destItemPath);
            } else if (entry.isFile()) {
                if (isBinaryFile(srcItemPath)) {
                    fs.copyFileSync(srcItemPath, destItemPath, fs.constants.COPYFILE_EXCL);
                } else {
                    const originalContent = fs.readFileSync(srcItemPath, 'utf8');
                    const processedContent = originalContent.replace(placeholderPattern, key => placeholders.get(key));
                    fs.writeFileSync(destItemPath, processedContent, { flag: 'wx' });
                }
            }
        }
    }

    const outputParent = path.dirname(outputDir);
    fs.mkdirSync(outputParent, { recursive: true });
    const stagingDir = fs.mkdtempSync(path.join(outputParent, '.tchmi-'));
    try {
        copyAndProcess(templateDir, stagingDir);
        // Remove only an empty output directory. A concurrent generation that has
        // already published its solution makes rmdir fail before any data is replaced.
        if (existingOutput) {
            fs.rmdirSync(outputDir);
        }
        fs.renameSync(stagingDir, outputDir);
    } finally {
        fs.rmSync(stagingDir, { recursive: true, force: true });
    }

    return {
        success: true,
        solutionPath: path.join(outputDir, `${solutionName}.sln`),
        hmiProjectPath: path.join(outputDir, hmiProjectName, `${hmiProjectName}.hmiproj`),
        controlProjectPath: path.join(outputDir, controlLibName, `${controlLibName}.hmiextproj`),
        solutionGuid,
        hmiGuid,
        controlGuid,
        controlName
    };
}

// CLI Execution support
if (require.main === module) {
    const args = process.argv.slice(2);
    const options = {};
    const flags = new Map([
        ['--name', 'solutionName'], ['-n', 'solutionName'],
        ['--dest', 'destinationFolder'], ['-d', 'destinationFolder'],
        ['--hmi', 'hmiProjectName'],
        ['--control', 'controlLibName'],
        ['--sample-control', 'sampleControlName'],
        ['--ts', 'tsVersion']
    ]);

    try {
        for (let i = 0; i < args.length; i += 2) {
            const option = flags.get(args[i]);
            const value = args[i + 1];
            if (!option || !value || flags.has(value)) {
                throw new Error('Invalid argument: ' + args[i]);
            }
            options[option] = value;
        }
        if (!options.solutionName || !options.destinationFolder) {
            throw new Error('Usage: node scaffold-hmi.js --name <SolutionName> --dest <DestinationDirectory>');
        }
        const res = scaffoldHmiSolution(options);
        console.log(JSON.stringify(res, null, 2));
    } catch (e) {
        console.error('Scaffolding failed:', e.message);
        process.exit(1);
    }
}

module.exports = { scaffoldHmiSolution };

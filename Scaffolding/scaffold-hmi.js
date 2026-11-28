/**
 * TwinCAT HMI & Framework Control Project Scaffolder
 * Generates production-ready, fully-wired Beckhoff TwinCAT HMI solutions
 * with guaranteed GUID matching, TcHmiSrv URLMAP, and tchmiconfig.json registration.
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

function scaffoldHmiSolution(options) {
    const {
        solutionName,
        destinationFolder,
        hmiProjectName = solutionName,
        controlLibName = `${solutionName}.Controls`,
        sampleControlName = null,
        tsVersion = '5.9.2'
    } = options;

    if (!solutionName || !destinationFolder) {
        throw new Error('solutionName and destinationFolder are required.');
    }

    const controlSafeName = controlLibName.replace(/\./g, '_');
    const controlName = sampleControlName || `${controlSafeName}Control`;

    const solutionGuid = `{${generateGuid()}}`;
    const hmiGuid = `{${generateGuid()}}`;
    const controlGuid = `{${generateGuid()}}`;
    const controlGuidLower = controlGuid.toLowerCase();

    const templateDir = path.resolve(__dirname, 'raw_template');
    if (!fs.existsSync(templateDir)) {
        throw new Error(`Template directory not found at: ${templateDir}`);
    }

    const outputDir = (path.basename(destinationFolder).toLowerCase() === solutionName.toLowerCase())
        ? destinationFolder
        : path.join(destinationFolder, solutionName);

    if (!fs.existsSync(outputDir)) {
        fs.mkdirSync(outputDir, { recursive: true });
    }

    console.log(`[Scaffold] Creating TwinCAT HMI Solution: ${solutionName}`);
    console.log(`[Scaffold] Target Directory: ${outputDir}`);
    console.log(`[Scaffold] HMI Project: ${hmiProjectName} (${hmiGuid})`);
    console.log(`[Scaffold] Control Library: ${controlLibName} (${controlGuid})`);
    console.log(`[Scaffold] Initial Control: ${controlName}`);
    console.log(`[Scaffold] TypeScript MSBuild Version: ${tsVersion}`);

    function mapDestinationPath(relPath) {
        let mapped = relPath
            .replace(/^LabProject\.sln$/, `${solutionName}.sln`)
            .replace(/^LabProject\.Controls(\/|\\|$)/, `${controlLibName}$1`)
            .replace(/LabProject\.Controls\.hmiextproj$/, `${controlLibName}.hmiextproj`)
            .replace(/LabProject_Controls\.nuspec$/, `${controlSafeName}.nuspec`)
            .replace(/LabProject_ControlsControl(\/|\\|$)/g, `${controlName}$1`)
            .replace(/LabProject_ControlsControl\./g, `${controlName}.`)
            .replace(/^LabProject(\/|\\|$)/, `${hmiProjectName}$1`)
            .replace(/LabProject\.hmiproj$/, `${hmiProjectName}.hmiproj`);
        return path.join(outputDir, mapped);
    }

    function replacePlaceholders(content) {
        let res = content;

        // Specific compound names first to avoid partial string replacements
        res = res.split('LabProject_ControlsControl').join(controlName);
        res = res.split('LabProject.Controls').join(controlLibName);
        res = res.split('LabProject_Controls').join(controlSafeName);
        res = res.split('LabProject').join(hmiProjectName);

        // GUID replacements
        res = res.split('D7F3443B-BB34-478F-8EF8-658D28D69A0E').join(solutionGuid.replace(/[{}]/g, ''));
        res = res.split('{D7F3443B-BB34-478F-8EF8-658D28D69A0E}').join(solutionGuid);

        res = res.split('48CE0FEC-9A74-4A0B-A83C-D813D412C1CB').join(hmiGuid.replace(/[{}]/g, ''));
        res = res.split('{48CE0FEC-9A74-4A0B-A83C-D813D412C1CB}').join(hmiGuid);

        // Control project GUID (both cases and with/without curly braces)
        res = res.split('0380aba8-d810-4ed0-bcdd-cb427d7bd902').join(controlGuidLower.replace(/[{}]/g, ''));
        res = res.split('0380ABA8-D810-4ED0-BCDD-CB427D7BD902').join(controlGuid.replace(/[{}]/g, ''));
        res = res.split('{0380aba8-d810-4ed0-bcdd-cb427d7bd902}').join(controlGuidLower);
        res = res.split('{0380ABA8-D810-4ED0-BCDD-CB427D7BD902}').join(controlGuid);

        // TypeScript MSBuild Version
        if (tsVersion) {
            res = res.split('5.9.2').join(tsVersion);
            res = res.split('$Microsoft.TypeScript.MSBuild_VERSION$').join(tsVersion);
        }

        return res;
    }

    function copyAndProcess(currentSrcDir, currentRelDir = '') {
        const entries = fs.readdirSync(currentSrcDir, { withFileTypes: true });

        for (const entry of entries) {
            const srcItemPath = path.join(currentSrcDir, entry.name);
            const relItemPath = path.join(currentRelDir, entry.name);

            // Skip unwanted artifacts
            if (['bin', 'obj', 'Packages', '.vs', '.git', '.engineering_servers'].includes(entry.name)) {
                continue;
            }
            if (entry.name.endsWith('.user') || entry.name.endsWith('.suo') || entry.name.endsWith('.cache')) {
                continue;
            }

            const destItemPath = mapDestinationPath(relItemPath);

            if (entry.isDirectory()) {
                if (!fs.existsSync(destItemPath)) {
                    fs.mkdirSync(destItemPath, { recursive: true });
                }
                copyAndProcess(srcItemPath, relItemPath);
            } else if (entry.isFile()) {
                const destDir = path.dirname(destItemPath);
                if (!fs.existsSync(destDir)) {
                    fs.mkdirSync(destDir, { recursive: true });
                }

                if (isBinaryFile(srcItemPath)) {
                    fs.copyFileSync(srcItemPath, destItemPath);
                } else {
                    const originalContent = fs.readFileSync(srcItemPath, 'utf8');
                    const processedContent = replacePlaceholders(originalContent);
                    fs.writeFileSync(destItemPath, processedContent, 'utf8');
                }
            }
        }
    }

    copyAndProcess(templateDir);

    console.log(`[Scaffold] Successfully generated solution at: ${outputDir}`);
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

    for (let i = 0; i < args.length; i++) {
        if (args[i] === '--name' || args[i] === '-n') options.solutionName = args[++i];
        else if (args[i] === '--dest' || args[i] === '-d') options.destinationFolder = args[++i];
        else if (args[i] === '--hmi') options.hmiProjectName = args[++i];
        else if (args[i] === '--control') options.controlLibName = args[++i];
        else if (args[i] === '--sample-control') options.sampleControlName = args[++i];
        else if (args[i] === '--ts') options.tsVersion = args[++i];
    }

    if (!options.solutionName || !options.destinationFolder) {
        console.error('Usage: node scaffold-hmi.js --name <SolutionName> --dest <DestinationDirectory>');
        console.error('Optional: --hmi <HmiName> --control <ControlLibName> --sample-control <ControlName> --ts <TsVersion>');
        process.exit(1);
    }

    try {
        const res = scaffoldHmiSolution(options);
        console.log(JSON.stringify(res, null, 2));
    } catch (e) {
        console.error('Scaffolding failed:', e.message);
        process.exit(1);
    }
}

module.exports = { scaffoldHmiSolution };

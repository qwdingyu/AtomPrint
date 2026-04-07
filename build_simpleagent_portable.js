/**
 * SimpleAgent portable frontend builder
 *
 * Goals:
 * 1) Build SimpleAgent pages as single-file HTML (inline CSS/JS/SDK)
 * 2) Write outputs to both publish dir and SimpleAgent/wwwroot/portable
 * 3) Reuse WebAgent atomprint-sdk.js to keep SDK parity across products
 */
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const {
    ensureDir,
    findExternalAssetRefs,
    findRemainingLocalAssetRefs,
    inlineCssLinks,
    inlineScriptTags,
    readUtf8,
    writeUtf8
} = require("./frontend_pack_common");

function sha256(content) {
    return crypto.createHash("sha256").update(content).digest("hex");
}

function syncSharedSdk(webRootSimple, webRootEnterprise) {
    const sourceSdkPath = path.join(webRootEnterprise, "atomprint-sdk.js");
    const targetSdkPath = path.join(webRootSimple, "atomprint-sdk.js");

    if (!fs.existsSync(sourceSdkPath) && !fs.existsSync(targetSdkPath)) {
        throw new Error("atomprint-sdk.js not found in both WebAgent and SimpleAgent.");
    }

    if (!fs.existsSync(sourceSdkPath)) {
        return {
            source: null,
            target: targetSdkPath,
            synced: false,
            reason: "enterprise_sdk_missing"
        };
    }

    const sourceContent = readUtf8(sourceSdkPath);
    const sourceHash = sha256(sourceContent);

    if (!fs.existsSync(targetSdkPath)) {
        writeUtf8(targetSdkPath, sourceContent);
        return {
            source: sourceSdkPath,
            target: targetSdkPath,
            synced: true,
            reason: "target_missing",
            hash: sourceHash
        };
    }

    const targetContent = readUtf8(targetSdkPath);
    const targetHash = sha256(targetContent);
    if (targetHash === sourceHash) {
        return {
            source: sourceSdkPath,
            target: targetSdkPath,
            synced: false,
            reason: "already_same",
            hash: sourceHash
        };
    }

    writeUtf8(targetSdkPath, sourceContent);
    return {
        source: sourceSdkPath,
        target: targetSdkPath,
        synced: true,
        reason: "updated",
        hash: sourceHash
    };
}

function buildPortableHtml(options) {
    const { sourceHtmlPath, outputHtmlPath, assetRootDir } = options;
    let html = readUtf8(sourceHtmlPath);

    // Remove Google Fonts references to keep portable pages network-independent.
    html = inlineCssLinks({
        html,
        htmlFilePath: sourceHtmlPath,
        assetRootDir,
        removeExternalLinks: true,
        removeExternalPredicate: (href) => /fonts\.googleapis\.com/i.test(href)
    });

    html = inlineScriptTags({
        html,
        htmlFilePath: sourceHtmlPath,
        assetRootDir
    });

    const externalRefs = findExternalAssetRefs(html);
    if (externalRefs.length > 0) {
        throw new Error(
            `${path.basename(sourceHtmlPath)} contains external refs after pack: ${externalRefs.join(", ")}`
        );
    }

    const remainingRefs = findRemainingLocalAssetRefs(html);
    if (remainingRefs.length > 0) {
        throw new Error(
            `${path.basename(sourceHtmlPath)} still has local refs after pack: ${remainingRefs.join(", ")}`
        );
    }

    writeUtf8(outputHtmlPath, html);
    return {
        outputHtmlPath,
        remainingRefs
    };
}

function main() {
    const rootDir = path.resolve(__dirname);
    const simpleWebRoot = path.join(rootDir, "SimpleAgent", "wwwroot");
    const enterpriseWebRoot = path.join(rootDir, "WebAgent", "wwwroot");
    const publishOutputDir = path.join(rootDir, "publish", "frontend", "simpleagent-portable");
    const runtimeOutputDir = path.join(simpleWebRoot, "portable");

    console.log("Starting SimpleAgent portable frontend build...");

    ensureDir(publishOutputDir);
    ensureDir(runtimeOutputDir);

    const sdkSync = syncSharedSdk(simpleWebRoot, enterpriseWebRoot);
    console.log("SDK sync:", sdkSync.reason);

    const pages = [
        { source: "index.html", output: "index.portable.html" },
        { source: "quick.html", output: "quick.portable.html" }
    ];

    const results = [];
    for (const page of pages) {
        const sourceHtmlPath = path.join(simpleWebRoot, page.source);
        if (!fs.existsSync(sourceHtmlPath)) {
            throw new Error(`missing source html: ${sourceHtmlPath}`);
        }

        const publishOutputPath = path.join(publishOutputDir, page.output);
        const runtimeOutputPath = path.join(runtimeOutputDir, page.output);

        const publishResult = buildPortableHtml({
            sourceHtmlPath,
            outputHtmlPath: publishOutputPath,
            assetRootDir: simpleWebRoot
        });

        // Copy to runtime folder so deployed app can serve /portable/*.portable.html directly.
        writeUtf8(runtimeOutputPath, readUtf8(publishOutputPath));

        results.push({
            source: sourceHtmlPath,
            publishOutput: publishResult.outputHtmlPath,
            runtimeOutput: runtimeOutputPath,
            remainingRefs: publishResult.remainingRefs
        });
    }

    const manifestPath = path.join(publishOutputDir, "manifest.json");
    const manifest = {
        profile: "simpleagent-portable",
        generatedAtUtc: new Date().toISOString(),
        sdkSync,
        outputs: results,
        usage: {
            publishArtifactsDir: publishOutputDir,
            runtimeRouteExamples: [
                "/portable/index.portable.html",
                "/portable/quick.portable.html"
            ]
        }
    };
    writeUtf8(manifestPath, JSON.stringify(manifest, null, 2));

    console.log("SUCCESS:");
    console.log(`   Publish artifacts : ${publishOutputDir}`);
    console.log(`   Runtime artifacts : ${runtimeOutputDir}`);
    console.log(`   Manifest          : ${manifestPath}`);
}

try {
    main();
} catch (error) {
    console.error("Build failed:", error.message);
    process.exitCode = 1;
}

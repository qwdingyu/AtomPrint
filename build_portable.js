/**
 * AtomPrint portable builder (WebAgent/AtomEditor)
 * Keeps legacy filename and reuses shared packer helpers.
 */
const path = require("path");
const {
    bundleEsModuleToIife,
    findExternalAssetRefs,
    findRemainingLocalAssetRefs,
    inlineCssLinks,
    inlineScriptTags,
    readUtf8,
    writeUtf8
} = require("./frontend_pack_common");

function packWebAgentPortable() {
    const baseDir = path.resolve(__dirname, "AtomEditor");
    const htmlPath = path.join(baseDir, "index.html");
    const mainEntryPath = path.join(baseDir, "js", "main.js");
    const outputPath = path.resolve(__dirname, "AtomPrint_Portable.html");

    console.log("Starting [AtomPrint] portable build...");

    try {
        let html = readUtf8(htmlPath);

        console.log("Inlining CSS...");
        html = inlineCssLinks({
            html,
            htmlFilePath: htmlPath
        });

        console.log("Inlining local scripts...");
        html = inlineScriptTags({
            html,
            htmlFilePath: htmlPath,
            shouldInline: (src) => !/js\/main\.js$/i.test(String(src || ""))
        });

        console.log("Bundling main.js...");
        const bundleCode = bundleEsModuleToIife(mainEntryPath);
        html = html.replace(
            /<script(?=[^>]*\btype=["']module["'])(?=[^>]*\bsrc=["']js\/main\.js["'])[^>]*>\s*<\/script>/i,
            `<script>\n${bundleCode}\n</script>`
        );

        const externalRefs = findExternalAssetRefs(html);
        if (externalRefs.length > 0) {
            throw new Error(`external CDN references remain in output: ${externalRefs.join(", ")}`);
        }

        const remainingRefs = findRemainingLocalAssetRefs(html);
        if (remainingRefs.length > 0) {
            throw new Error(`local refs remain in output after pack: ${remainingRefs.join(", ")}`);
        }

        writeUtf8(outputPath, html);
        console.log(`SUCCESS: ${outputPath}`);
    } catch (error) {
        console.error("Build failed:", error.message);
        process.exitCode = 1;
    }
}

packWebAgentPortable();

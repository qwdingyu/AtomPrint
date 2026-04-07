const fs = require("fs");
const path = require("path");
const { execFileSync } = require("child_process");

function ensureDir(dirPath) {
    fs.mkdirSync(dirPath, { recursive: true });
}

function readUtf8(filePath) {
    return fs.readFileSync(filePath, "utf-8");
}

function writeUtf8(filePath, content) {
    ensureDir(path.dirname(filePath));
    fs.writeFileSync(filePath, content, "utf-8");
}

function fileExists(filePath) {
    return fs.existsSync(filePath);
}

function resolveExecutable(candidates) {
    for (const candidate of candidates) {
        if (!candidate) continue;
        try {
            if (path.isAbsolute(candidate)) {
                if (fileExists(candidate)) {
                    return candidate;
                }
            } else {
                execFileSync("which", [candidate], { stdio: "pipe" });
                return candidate;
            }
        } catch {
            // continue
        }
    }
    return "";
}

function stripQueryAndHash(assetRef) {
    return String(assetRef || "").split("#")[0].split("?")[0];
}

function isExternalRef(assetRef) {
    const ref = String(assetRef || "").trim();
    if (!ref) return false;
    return /^(https?:)?\/\//i.test(ref) || ref.startsWith("data:") || ref.startsWith("mailto:");
}

function resolveAssetPath(assetRef, htmlFilePath, assetRootDir) {
    const cleanRef = stripQueryAndHash(assetRef);
    if (!cleanRef) return "";

    if (cleanRef.startsWith("/")) {
        const root = assetRootDir || path.dirname(htmlFilePath);
        return path.resolve(root, "." + cleanRef);
    }

    return path.resolve(path.dirname(htmlFilePath), cleanRef);
}

function inlineCssLinks(options) {
    const {
        html,
        htmlFilePath,
        assetRootDir,
        removeExternalLinks = false,
        removeExternalPredicate = null
    } = options;

    return html.replace(/<link\b[^>]*href\s*=\s*(['"])([^"']+)\1[^>]*>/gi, (match, _q, href) => {
        const cleanRef = stripQueryAndHash(href);
        const isStyleLink =
            /rel\s*=\s*(['"])stylesheet\1/i.test(match) ||
            /\.css$/i.test(cleanRef);
        if (!isStyleLink) {
            return match;
        }

        if (isExternalRef(href)) {
            if (removeExternalLinks && (!removeExternalPredicate || removeExternalPredicate(href))) {
                return "";
            }
            return match;
        }

        const cssPath = resolveAssetPath(href, htmlFilePath, assetRootDir);
        if (!fileExists(cssPath)) {
            return match;
        }

        const css = readUtf8(cssPath);
        return `<style data-inline-from="${href}">\n${css}\n</style>`;
    });
}

function inlineScriptTags(options) {
    const {
        html,
        htmlFilePath,
        assetRootDir,
        shouldInline = null
    } = options;

    return html.replace(/<script\b([^>]*?)src\s*=\s*(['"])([^"']+)\2([^>]*)>\s*<\/script>/gi, (match, before, _q, src, after) => {
        const cleanRef = stripQueryAndHash(src);
        const isJs = /\.js$/i.test(cleanRef);
        if (!isJs || isExternalRef(src)) {
            return match;
        }

        if (typeof shouldInline === "function" && !shouldInline(src, before, after)) {
            return match;
        }

        const jsPath = resolveAssetPath(src, htmlFilePath, assetRootDir);
        if (!fileExists(jsPath)) {
            return match;
        }

        const js = readUtf8(jsPath);
        const rawAttrs = `${before || ""} ${after || ""}`.trim();
        const hasDefer = /\bdefer\b/i.test(rawAttrs);
        const cleanedAttrs = rawAttrs
            .replace(/\bdefer\b/gi, " ")
            .replace(/\s+/g, " ")
            .trim();
        const attrSegment = cleanedAttrs ? ` ${cleanedAttrs}` : "";
        const jsBody = hasDefer
            ? `window.addEventListener("DOMContentLoaded", function () {\n${js}\n});`
            : js;
        return `<script${attrSegment} data-inline-from="${src}">\n${jsBody}\n</script>`;
    });
}

function bundleEsModuleToIife(entryFilePath, options = {}) {
    const minify = options.minify !== false;
    const tempBundlePath = path.resolve(process.cwd(), `.tmp_bundle_${Date.now()}_${Math.random().toString(16).slice(2)}.js`);
    const args = [entryFilePath, "--bundle", "--format=iife"];
    if (minify) {
        args.push("--minify");
    }
    args.push(`--outfile=${tempBundlePath}`);

    try {
        const localEsbuild = path.resolve(process.cwd(), "node_modules", ".bin", "esbuild");
        const npxPath = resolveExecutable([
            process.env.NPX_BIN || "",
            path.resolve(path.dirname(process.execPath), "npx"),
            "/opt/homebrew/bin/npx",
            "/usr/local/bin/npx",
            "/usr/bin/npx",
            "npx"
        ]);
        const execEnv = {
            ...process.env,
            PATH: `${path.dirname(process.execPath)}:${process.env.PATH || ""}`
        };

        if (fileExists(localEsbuild)) {
            execFileSync(localEsbuild, args, { stdio: "pipe", env: execEnv });
        } else if (npxPath) {
            execFileSync(npxPath, ["esbuild", ...args], { stdio: "pipe", env: execEnv });
        } else {
            throw new Error("esbuild not found. Install via `npm i -D esbuild` or provide npx in PATH.");
        }

        const bundledCode = readUtf8(tempBundlePath);
        fs.unlinkSync(tempBundlePath);
        return bundledCode;
    } catch (error) {
        if (fileExists(tempBundlePath)) {
            fs.unlinkSync(tempBundlePath);
        }
        throw error;
    }
}

function findRemainingLocalAssetRefs(html) {
    const refs = [];
    const linkRegex = /<link\b[^>]*href\s*=\s*(['"])([^"']+)\1[^>]*>/gi;
    const scriptRegex = /<script\b[^>]*src\s*=\s*(['"])([^"']+)\1[^>]*>\s*<\/script>/gi;

    let match = null;
    while ((match = linkRegex.exec(html)) !== null) {
        const href = match[2];
        const clean = stripQueryAndHash(href);
        if (/\.css$/i.test(clean) && !isExternalRef(href)) {
            refs.push(href);
        }
    }

    while ((match = scriptRegex.exec(html)) !== null) {
        const src = match[2];
        const clean = stripQueryAndHash(src);
        if (/\.js$/i.test(clean) && !isExternalRef(src)) {
            refs.push(src);
        }
    }

    return refs;
}

function findExternalAssetRefs(html) {
    const refs = [];
    const tagRegex = /<(script|link)\b[^>]*(src|href)\s*=\s*(['"])((https?:)?\/\/[^"']+)\3[^>]*>/gi;
    const importRegex = /@import\s+url\(\s*(['"])?((https?:)?\/\/[^"')\s]+)\1?\s*\)/gi;

    let match = null;
    while ((match = tagRegex.exec(html)) !== null) {
        refs.push(match[4]);
    }

    while ((match = importRegex.exec(html)) !== null) {
        refs.push(match[2]);
    }

    return refs;
}

module.exports = {
    bundleEsModuleToIife,
    ensureDir,
    findExternalAssetRefs,
    fileExists,
    findRemainingLocalAssetRefs,
    inlineCssLinks,
    inlineScriptTags,
    readUtf8,
    writeUtf8
};

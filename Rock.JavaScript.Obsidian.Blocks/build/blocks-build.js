/* eslint-disable */
//
// Builds the blocks as the obsidian-build command does, from the same obsidian.config.json, and
// adds the one option that command does not pass on to its library: "minify", a list of folders
// under the source whose files are written minified. Every other file is built as before. The
// source map is written beside each file either way.
//
// Run once:   node build/blocks-build.js
// Watch mode: node build/blocks-build.js --watch
//
const path = require("path");
// The package has no main entry, so the library is reached through its compiled path, as the
// framework's build does.
const { buildAll, defineBuilders, watchAll } = require("@sparkdevnetwork/obsidian-build-tools/dist/lib.js");
const config = require("../obsidian.config.json");

const projectPath = path.resolve(__dirname, "..");

/**
 * Defines the builders of one folder under the source, or of all of it.
 *
 * @param {string} folder The folder, relative to the source; empty for all of it.
 * @param {{ minify?: boolean, exclude?: string[] }} options What sets this folder apart.
 */
function defineFolder(folder, options) {
    return defineBuilders(path.join(projectPath, config.source, folder), path.join(projectPath, "dist", folder), {
        copy: config.copy ? path.join(projectPath, config.destination, folder) : undefined,
        staticFiles: config.staticFiles,
        ...options
    });
}

const builders = [
    ...defineFolder("", { exclude: config.minify.map(folder => `${folder}/**`) }),
    ...config.minify.flatMap(folder => defineFolder(folder, { minify: true }))
];

module.exports = { builders };

if (require.main === module) {
    const run = process.argv.includes("--watch") ? watchAll : buildAll;

    // The library has already printed what failed.
    run(builders, { parallel: true }).catch(() => {
        process.exitCode = 1;
    });
}

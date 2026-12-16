const { pathsToModuleNameMapper } = require("ts-jest");
const { compilerOptions } = require("./tsconfig.base.json");

const paths = { ...compilerOptions.paths };

for (const key of Object.keys(paths)) {
    const values = paths[key];

    paths[key] = values.map(v => {
        return v.replace("/dist/", "/");
    });
}

/** @type {import('ts-jest/dist/types').TsJestCompileOptions} */
module.exports = {
    preset: "ts-jest",
    // jsdom, with a fake clock whose async advance does not wait on the real clock; see the file.
    testEnvironment: "<rootDir>/tests/environment.js",
    testEnvironmentOptions: {
        customExportConditions: ["node", "node-addons"]
    },
    setupFilesAfterEnv: [
        "<rootDir>/tests/setup.ts"
    ],
    testMatch: [
        "./**/?(*.)+(spec|test).ts"
    ],
    transform: {
        "^.+\\.ts$": [
            "ts-jest",
            {
                tsconfig: "./tests/tsconfig.json"
            }
        ],
        "^.+\\.obs$": [
            "@vue/vue3-jest",
            {
            }
        ]
    },
    moduleFileExtensions: ["js", "jsx", "ts", "tsx", "json", "node", "d.ts", "obs"],
    moduleNameMapper: {
        "^vue$": __dirname + "/node_modules/vue/index",
        // marked only ships an ES module build to Node, which Jest can't
        // load without a transform, so use its UMD build instead.
        "^marked$": __dirname + "/../Rock.JavaScript.Obsidian/node_modules/marked/lib/marked.umd.js",
        ...pathsToModuleNameMapper(paths, { prefix: __dirname })
    }
};

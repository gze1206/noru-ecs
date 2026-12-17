import { dotnet } from './_framework/dotnet.js';
const runtime = await dotnet.create();
const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
await runtime.runMain();
window.worldImageHash = exports.ImageHashApi.Hash();

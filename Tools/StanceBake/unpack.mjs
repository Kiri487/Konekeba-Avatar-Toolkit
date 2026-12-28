// node unpack.mjs <folder> <name>... : writes <name>.json with the plain tracks of each <name>.glb.
import fs from 'fs';
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { MeshoptDecoder } from 'meshoptimizer';

await MeshoptDecoder.ready;
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder });
const [folder, ...names] = process.argv.slice(2);
const list = a => Array.from({ length: a.getCount() }, (_, i) => a.getElement(i, []));
for (const name of names) {
  const root = (await io.read(`${folder}/${name}.glb`)).getRoot();
  const nodes = {};
  for (const n of root.listNodes())
    nodes[n.getName()] = { p: n.getParentNode()?.getName() ?? null, t: n.getTranslation(), r: n.getRotation() };
  const tracks = root.listAnimations()[0].listChannels().map(c => ({
    n: c.getTargetNode().getName(), k: c.getTargetPath(), i: c.getSampler().getInterpolation(),
    t: list(c.getSampler().getInput()).map(x => x[0]), v: list(c.getSampler().getOutput())
  }));
  fs.writeFileSync(`${folder}/${name}.json`, JSON.stringify({ nodes, tracks }));
}

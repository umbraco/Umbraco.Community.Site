// Downloads the map's label glyphs and icon sprite from protomaps/basemaps-assets into the site's wwwroot.
import { mkdir, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const commit = "028c18f713baecad011301ff7a69acc39bcc2ae7";
const base = `https://raw.githubusercontent.com/protomaps/basemaps-assets/${commit}`;
const fonts = ["Noto Sans Regular", "Noto Sans Medium", "Noto Sans Italic"];
const ranges = ["0-255", "256-511", "8192-8447"];
const sprites = ["light.json", "light.png", "light@2x.json", "light@2x.png"];

const here = path.dirname(fileURLToPath(import.meta.url));
const out = path.resolve(here, "../../src/UmbracoCommunity.Web.UI/wwwroot/map");

const files = [
    ...fonts.flatMap((font) => ranges.map((range) => `fonts/${font}/${range}.pbf`)),
    ...sprites.map((sprite) => `sprites/v4/${sprite}`),
    "fonts/OFL.txt",
];

for (const file of files) {
    const response = await fetch(`${base}/${file.split("/").map(encodeURIComponent).join("/")}`);
    if (!response.ok) throw new Error(`${file}: HTTP ${response.status}`);
    const target = path.join(out, file.replace("sprites/v4/", "sprites/"));
    await mkdir(path.dirname(target), { recursive: true });
    await writeFile(target, Buffer.from(await response.arrayBuffer()));
    console.log(`${file} → ${path.relative(out, target)}`);
}

// Writes src/Atya.Admin.Ui/THIRD-PARTY-NOTICES.md and the font licences in src/Atya.Admin.Ui/licenses:
// the licence text of every production npm dependency that the admin UI bundle can contain.
// Run `npm ci` first, then `npm run notices` (or `node scripts/third-party-notices.mjs`) after changing a dependency,
// and commit the result. `--check` fails when the committed files differ (used by CI).
import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, "..");
const uiDir = resolve(root, "../../src/Atya.Admin.Ui");
const check = process.argv.includes("--check");

const lock = JSON.parse(readFileSync(join(root, "package-lock.json"), "utf8"));
const packages = [];
for (const [path, info] of Object.entries(lock.packages)) {
  if (!path || info.dev || info.optional || !path.startsWith("node_modules/")) continue;
  const dir = join(root, path);
  if (!existsSync(join(dir, "package.json"))) throw new Error(`${path} is not installed; run npm ci first.`);
  const manifest = JSON.parse(readFileSync(join(dir, "package.json"), "utf8"));
  const licenseName = readdirSync(dir).find((name) => /^licen[cs]e([-.].*)?$/i.test(name));
  const licenseFile = licenseName ? join(dir, licenseName) : undefined;
  packages.push({
    name: manifest.name,
    version: manifest.version,
    license: typeof manifest.license === "string" ? manifest.license : (manifest.license?.type ?? "see package"),
    homepage: manifest.homepage ?? (typeof manifest.repository === "string" ? manifest.repository : manifest.repository?.url ?? ""),
    text: licenseFile ? readFileSync(licenseFile, "utf8").replace(/\r\n/g, "\n").trim() : null,
  });
}
packages.sort((a, b) => a.name.localeCompare(b.name));

const fonts = ["@fontsource/ibm-plex-sans", "@fontsource/jetbrains-mono"];
const fontFile = (name) => name.replace("@fontsource/", "OFL-") + ".txt";

const out = [];
out.push("# Third-party notices", "");
out.push("`Atya.Admin.Ui` bundles the admin UI built from `frontend/admin`. The bundle contains the open source components below. Their licence texts follow.", "");
out.push("The fonts **IBM Plex Sans** and **JetBrains Mono** (npm packages `@fontsource/ibm-plex-sans` and `@fontsource/jetbrains-mono`) are licensed under the **SIL Open Font License 1.1**. The full texts, with the copyright lines of the font authors, are in the `licenses` folder of this package.", "");
out.push("## Components", "", "| Package | Version | Licence |", "|---|---|---|");
for (const p of packages) out.push(`| ${p.name} | ${p.version} | ${p.license} |`);
out.push("", "## Licence texts", "");

const groups = new Map();
for (const p of packages) {
  if (fonts.includes(p.name)) continue;
  const key = p.text ?? `(no licence file; declared licence: ${p.license})`;
  if (!groups.has(key)) groups.set(key, []);
  groups.get(key).push(`${p.name} ${p.version}`);
}
for (const [text, names] of groups) {
  out.push(`### ${names.join(", ")}`, "", "```text", text, "```", "");
}
const notices = out.join("\n").replace(/\n{3,}/g, "\n\n").trimEnd() + "\n";

const files = [[join(uiDir, "THIRD-PARTY-NOTICES.md"), notices]];
for (const name of fonts) {
  const p = packages.find((x) => x.name === name);
  if (!p?.text) throw new Error(`${name} has no licence file.`);
  files.push([join(uiDir, "licenses", fontFile(name)), p.text + "\n"]);
}

let stale = false;
for (const [file, content] of files) {
  if (check) {
    if (!existsSync(file) || readFileSync(file, "utf8").replace(/\r\n/g, "\n") !== content) {
      console.error(`${file} is out of date; run npm run notices in frontend/admin.`);
      stale = true;
    }
  } else {
    mkdirSync(dirname(file), { recursive: true });
    writeFileSync(file, content);
    console.log(`wrote ${file}`);
  }
}
if (stale) process.exit(1);

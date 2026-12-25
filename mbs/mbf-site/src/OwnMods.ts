// MBS: The mods that are not on ModsBeforeFriday's list: Vivify, Replay4Vivify and HighSaber, test builds of Vivify and VTR, and mods that
// HighSaber's admins approved when their makers asked for them at mods.mbs.highsaber.ing.
// All of it is read when the list of mods is loaded, so a new release shows up by itself.

import { Log } from "./Logging";
import { trimGameVersion } from "./Models";
import { ModRepoMod, VersionedModRepo } from "./ModsRepo";
import { gt as semverGt, valid as semverValid } from "semver";

const HIGHSABER = "https://highsaber.ing";
const VIVIFY = "trail-b1az3r/vivify-quest";
const VTR = "trail-b1az3r/vivify-to-reesabers";

interface Asset { name: string, browser_download_url: string }
interface Release { tag_name: string, published_at: string, assets: Asset[] }
interface SiteFile { name: string }

/// A nightly or dev build that can be chosen in the menu
export interface TestBuild {
    label: string,
    mod: ModRepoMod
}

export interface OwnMods {
    repo: VersionedModRepo,
    builds: TestBuild[],
    // What could not be loaded, by name
    missing: string[]
}

async function getJson<T>(url: string): Promise<T> {
    const response = await fetch(url);
    if(!response.ok) {
        throw new Error(`${url} answered ${response.status}`);
    }
    return await response.json() as T;
}

const KEEP_FOR_MS = 10 * 60 * 1000;

/// GitHub answers each address 60 times an hour, so an answer is kept for 10 minutes, and an older one is used when GitHub refuses.
async function release(repo: string, which: string): Promise<Release> {
    const key = `release ${repo} ${which}`;
    let kept: { at: number, release: Release } | null = null;
    try {
        kept = JSON.parse(sessionStorage.getItem(key) ?? "null");
    }   catch { /* Asked for again below */ }
    if(kept !== null && Date.now() - kept.at < KEEP_FOR_MS) {
        return kept.release;
    }

    try {
        const { tag_name, published_at, assets } = await getJson<Release>(`https://api.github.com/repos/${repo}/releases/${which}`);
        const release = { tag_name, published_at, assets: assets.map(({ name, browser_download_url }) => ({ name, browser_download_url })) };
        try {
            sessionStorage.setItem(key, JSON.stringify({ at: Date.now(), release }));
        }   catch { /* Without storage it is asked for each time */ }
        return release;
    }   catch(e) {
        if(kept !== null) {
            return kept.release;
        }
        throw e;
    }
}

const about = {
    vivify: { id: "vivify", author: "Rayla", source: `https://github.com/${VIVIFY}`, description: "Shows Vivify maps with their own models, effects and custom notes on Quest." },
    vtr: { id: "vtr", author: "trail-b1az3r", source: `https://github.com/${VTR}`, description: "Turns the custom sabers and notes of installed Vivify maps into ReeSabers presets." },
    replay: { id: "replay4vivify", author: "GRFN, changed by trail-b1az3r", source: `https://github.com/${VIVIFY}`, description: "Records your plays, plays them back with Vivify effects and renders them as videos." },
    highsaber: { id: "highsaber", author: "HighSaber", source: "https://github.com/trail-b1az3r/high-saber", description: "A leaderboard with its own pp, where players choose what gets ranked, with replays." }
};

function entry(info: typeof about.vivify, name: string, version: string, download: string): ModRepoMod {
    return { ...info, name, version, download, cover: null, modloader: "Scotland2" };
}

// The version of the game a file is for. Files of Vivify and VTR that don't name one are for 1.40.8.
const gameOf = (file: string) => /-bs(\d+\.\d+\.\d+)/.exec(file)?.[1] ?? "1.40.8";

/// Finds the files of a mod in a release: its version, and whether it is the lite one.
export function filesOf(assets: Asset[], prefix: string, game: string) {
    const found: { version: string, build: string | null, lite: boolean, url: string }[] = [];
    for(const { name, browser_download_url } of assets) {
        const match = new RegExp(`^${prefix}(-Lite)?(?:-Dev)?-v(\\d+\\.\\d+\\.\\d+)(?:-(.+))?\\.qmod$`).exec(name);
        if(match !== null && gameOf(name) === game) {
            const build = match[3]?.replace(/-?bs\d+\.\d+\.\d+$/, "") || null;
            found.push({ lite: match[1] !== undefined, version: match[2], build, url: browser_download_url });
        }
    }
    return found.sort((a, b) => Number(a.lite) - Number(b.lite));
}

/// Finds the newest file of a mod on highsaber.ing, whose names look like HighSaber-0.1.30-1.40.8.qmod.
export function newestOnSite(files: SiteFile[], prefix: string, game: string) {
    let newest: { version: string, url: string } | null = null;
    for(const { name } of files) {
        const match = new RegExp(`^${prefix}-(\\d+\\.\\d+\\.\\d+)-(\\d+\\.\\d+\\.\\d+)\\.qmod$`).exec(name);
        if(match !== null && match[2] === game && (newest === null || semverGt(match[1], newest.version))) {
            newest = { version: match[1], url: `${HIGHSABER}/api/downloads/${encodeURIComponent(name)}` };
        }
    }
    return newest;
}

const day = (when: string) => new Date(when).toLocaleDateString("en", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" });

export async function loadOwnMods(gameVersion: string): Promise<OwnMods> {
    const game = trimGameVersion(gameVersion);
    const own: OwnMods = { repo: {}, builds: [], missing: [] };

    const add = (mod: ModRepoMod) => {
        if(semverValid(mod.version) !== null) {
            own.repo[mod.id] = { ...own.repo[mod.id], [mod.version]: mod };
        }
    };
    const attempt = async (name: string, load: () => Promise<void>) => {
        try {
            await load();
        }   catch(e) {
            Log.warn(`Could not load ${name}: ${e}`);
            own.missing.push(name);
        }
    };
    const builds = (info: typeof about.vivify, name: string, prefix: string, kind: string, from: Release) =>
        filesOf(from.assets, prefix, game).map(file => ({
            label: `${name}${file.lite ? " Lite" : ""} ${file.version} ${kind}, ${day(from.published_at)}`,
            mod: entry(info, `${name}${file.lite ? " Lite" : ""} (${kind})`, file.version, file.url)
        }));

    const [nightly, vtrNightly, vtrDev]: TestBuild[][] = [[], [], []];
    await Promise.all([
        attempt("Vivify", async () => {
            const latest = await release(VIVIFY, "latest");
            const [full] = filesOf(latest.assets, "Vivify", game);
            if(full !== undefined && !full.lite) {
                add(entry(about.vivify, "Vivify", full.version, full.url));
            }
            // It also brings Replay4Vivify. The newer of this one and the site's is shown
            const [replay] = filesOf(latest.assets, "Replay4Vivify", game);
            if(replay !== undefined) {
                add(entry(about.replay, "Replay4Vivify", replay.version, replay.url));
            }
        }),
        attempt("HighSaber", async () => {
            // On the same server, so the page can ask it directly
            const { open, files } = await getJson<{ open: boolean, files: SiteFile[] }>("/api/downloads");
            if(!open) {
                return;
            }
            const highsaber = newestOnSite(files, "HighSaber", game), replay = newestOnSite(files, "Replay4Vivify", game);
            if(highsaber !== null) {
                add(entry(about.highsaber, "HighSaber", highsaber.version, highsaber.url));
            }
            if(replay !== null) {
                add(entry(about.replay, "Replay4Vivify", replay.version, replay.url));
            }
        }),
        attempt("Requested mods", async () => {
            // On the same server too. By version of the game, then ID, then version
            const requested = await getJson<{ [game: string]: VersionedModRepo }>("/api/mbs/mods");
            for(const [version, repo] of Object.entries(requested)) {
                if(trimGameVersion(version) !== game) {
                    continue;
                }
                for(const versions of Object.values(repo)) {
                    Object.values(versions).forEach(add);
                }
            }
        }),
        attempt("Vivify nightly", async () => { nightly.push(...builds(about.vivify, "Vivify", "Vivify", "nightly", await release(VIVIFY, "tags/nightly"))); }),
        attempt("VTR nightly", async () => { vtrNightly.push(...builds(about.vtr, "VTR", "VTR", "nightly", await release(VTR, "tags/nightly"))); }),
        attempt("VTR dev", async () => { vtrDev.push(...builds(about.vtr, "VTR", "VTR", "dev", await release(VTR, "tags/dev"))); })
    ]);
    own.builds = [...nightly, ...vtrNightly, ...vtrDev];
    return own;
}

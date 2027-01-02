import { KeptMods, ModStatus } from '../Messages';
import { trimGameVersion } from '../Models';
import "../css/KeptMods.css";
import { Collapsible } from './Collapsible';

export function countMods(count: number): string {
    return count === 1 ? "1 mod" : `${count} mods`;
}

export function keptModsFor(modStatus: ModStatus, version: string): KeptMods | undefined {
    return modStatus.kept_mods.find(kept => kept.version === version);
}

// What happened to the mods while the game's version was changed
export function MovedMods({ modStatus }: { modStatus: ModStatus }) {
    const { kept, restored, carried } = modStatus.moved ?? {};
    return <>
        {carried && carried.length > 0 &&
            <p>{carried.join(", ")} carried over from the newer version {carried.length === 1 ? "is" : "are"} back on, right after OST 7.</p>}
        {restored && restored.damaged.length === 0 && restored.failed_mods.length === 0 &&
            <p>Your mods for {trimGameVersion(restored.version)} are back, and all {restored.files} of their files match their SHA-1. &#9989;</p>}
        {restored && restored.damaged.length > 0 && <>
            <p className="warning">Your mods for {trimGameVersion(restored.version)} are back, but {restored.damaged.length} of their files were damaged or missing:</p>
            <div className="codeBox keptModsFiles">{restored.damaged.map(file => <p key={file}>{file}</p>)}</div>
            <p>{restored.failed_mods.length === 0 && "MBS put the files that mods need back from the mods' own packages. "}What was damaged is still in <code>ModsBeforeSunday/Kept mods</code> on your Quest.</p>
        </>}
        {restored && restored.failed_mods.length > 0 &&
            <p className="warning">These mods need to be installed again: {restored.failed_mods.join(", ")}</p>}
        {kept && kept.mods > 0 &&
            <p>Your {countMods(kept.mods)} for {trimGameVersion(kept.version)} {kept.mods === 1 ? "is" : "are"} kept on your Quest, and will come back when you go back to that version.</p>}
    </>
}

export function KeptModsList({ modStatus }: { modStatus: ModStatus }) {
    if (modStatus.kept_mods.length === 0) { return <></>; }
    const kept = modStatus.kept_mods.filter(mods => !mods.left_over);
    const leftOver = modStatus.kept_mods.filter(mods => mods.left_over);

    return <Collapsible title="Mods for other versions">
        <p>These come back by themselves when MBS changes your game to their version.</p>
        {kept.length > 0 && <>
            <h4>Kept by MBS</h4>
            <p>Each file is checked against its SHA-1 when it comes back.</p>
            <Versions mods={kept} />
        </>}
        {leftOver.length > 0 && <>
            <h4>Left over from ModsBeforeFriday</h4>
            <p>Not moved yet. They go to <code>ModsBeforeSunday/Kept mods</code> the next time MBS changes your game's version.</p>
            <Versions mods={leftOver} />
        </>}
    </Collapsible>
}

function Versions({ mods }: { mods: KeptMods[] }) {
    return <ul>
        {mods.map(kept => <li key={kept.version}>
            <b>{trimGameVersion(kept.version)}</b>: {countMods(kept.mods)}, in <code className="keptModsFolder">{kept.folder.replace("/sdcard/", "")}</code>
        </li>)}
    </ul>
}

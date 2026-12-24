import { useState } from "react";
import { ModRepoMod } from "../ModsRepo";
import { TestBuild } from "../OwnMods";
import DownloadIcon from '../icons/download-icon.svg';
import '../css/TestBuilds.css';

// MBS: Chooses a nightly or dev build of a mod to install.
export function TestBuilds({ builds, missing, onInstall }: { builds: TestBuild[], missing: string[], onInstall: (mod: ModRepoMod) => void }) {
    const [chosen, setChosen] = useState(0);
    const failed = missing.filter(name => /nightly|dev/.test(name));
    if(builds.length === 0 && failed.length === 0) {
        return null;
    }

    return <div className="testBuilds container">
        <label htmlFor="testBuild">Nightly and dev builds</label>
        {builds.length > 0 && <div className="testBuildsRow">
            <select id="testBuild" value={chosen} onChange={ev => setChosen(Number(ev.target.value))}>
                {builds.map((build, i) => <option key={build.mod.download} value={i}>{build.label}</option>)}
            </select>
            <button className="installMod" onClick={() => onInstall(builds[chosen].mod)}>
                Install
                <img src={DownloadIcon} alt="" />
            </button>
        </div>}
        <p>These are untested and can break your game. They replace the version you have.</p>
        {failed.length > 0 && <p>Not loaded: {failed.join(", ")}. GitHub may be limiting requests, so try again in an hour.</p>}
    </div>
}

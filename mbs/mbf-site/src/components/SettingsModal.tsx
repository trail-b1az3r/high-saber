import { useState } from "react";
import { Modal } from "./Modal";
import { Slider } from "./Slider";
import { Collapsible } from "./Collapsible";
import { useEmergency } from "../Emergency";
import "../css/SettingsModal.css";
import { getBgUserPreference, setBgUserPreference } from "../AnimatedBackground";

export function SettingsModal({ isVisible, onClose }: { isVisible: boolean, onClose: () => void }) {
    const [bgEnabled, setBgEnabled] = useState(getBgUserPreference());

    return <Modal isVisible={isVisible}>
        <h2>Settings</h2>
        <div className="horizontalCenter">
            <p>Show animated background</p>        
            <Slider on={bgEnabled} valueChanged={enabled => {
                setBgEnabled(enabled);
                setBgUserPreference(enabled);
            }}/>
        </div>

        <div className="emergency">
            <Collapsible title="Emergency">
                <Emergency />
            </Collapsible>
        </div>

        <div className="confirmButtons">
            <button onClick={onClose}>OK</button>
        </div>
    </Modal>
}

function Emergency() {
    const { skipCrc, setSkipCrc } = useEmergency();

    if(skipCrc) {
        return <>
            <p className="warning">The CRC check is off until you close this page.</p>
            <button onClick={() => setSkipCrc(false)}>Turn it back on</button>
        </>
    }

    return <>
        <p>Before a downgrade, MBS checks that your game's files are exactly the ones the downgrade was made for (a CRC check).
            If they aren't, it stops, and you have to reinstall the game.</p>
        <p>Without the check it goes on anyway. MBS then looks for damage in the result before it replaces your game, but the game may still crash.
            Only use this with your own copy of the game, when reinstalling didn't help.</p>
        <button className="hiddenButton" onClick={() => setSkipCrc(true)}>turn off the CRC check</button>
    </>
}
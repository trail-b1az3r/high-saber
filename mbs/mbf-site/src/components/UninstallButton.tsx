import { uninstallBeatSaber } from '../DeviceModder';
import { useDeviceStore } from '../DeviceStore';
import { ModStatus, Space } from '../Messages';

export function gigabytes(bytes: number): string {
    return `${(bytes / 1e9).toFixed(1)} GB`;
}

// How much has to be freed before the game can be installed and modded again, or null if there is enough room
export function missingSpace(space: Space | null): string | null {
    if (space === null || space.needed === null || space.free >= space.needed) { return null; }
    return gigabytes(Math.ceil((space.needed - space.free) / 1e8) * 1e8);
}

export function SpaceWarning({ space }: { space: Space | null }) {
    const missing = missingSpace(space);
    if (missing === null) { return <></>; }

    return <p className="warning">Your Quest is too full to install and mod Beat Saber again. Free up {missing} more first, then refresh this page. It has {gigabytes(space!.free)} free and needs about {gigabytes(space!.needed!)} for a moment.</p>
}

// Uninstalls the game, and warns first if the headset is too full to get it back
export function UninstallButton({ modStatus, quit }: { modStatus: ModStatus, quit: () => void }) {
    const { device } = useDeviceStore((state) => ({ device: state.device }));
    const missing = missingSpace(modStatus.space);

    return <>
        <SpaceWarning space={modStatus.space} />
        <button onClick={async () => {
            if (!device) return;

            await uninstallBeatSaber(device);
            quit();
        }}>{missing === null ? "Uninstall Beat Saber" : "Uninstall anyway"}</button>
    </>
}

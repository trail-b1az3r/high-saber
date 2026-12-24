import { create } from "zustand";

// MBS: Whether downgrading skips the CRC check of the game's files.
// Not stored on purpose: it is off again when the page is opened the next time.
export const useEmergency = create<{ skipCrc: boolean, setSkipCrc: (skip: boolean) => void }>(set => ({
    skipCrc: false,
    setSkipCrc: skipCrc => set({ skipCrc })
}));

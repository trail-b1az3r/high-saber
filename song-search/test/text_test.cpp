// The parts of the filters that don't need the game. See test/run.sh
#include "Util/TextUtil.hpp"

#include <cstdio>
#include <cstdlib>

using namespace BetterSongSearch::Util;

static void Check(bool ok, char const* what) {
    if (!ok) {
        std::printf("FAILED: %s\n", what);
        std::exit(1);
    }
}

/// Whether the filter shows a song of this artist
static bool Shows(char const* filter, char const* artist) {
    auto [names, hide] = parseArtists(filter);
    return names.empty() || matchesArtist(toLower(artist), names) != hide;
}

int main() {
    Check(Shows("", "YOASOBI") && Shows(" , ", "YOASOBI") && Shows("!", "YOASOBI"), "nothing typed shows everything");
    Check(Shows("yoasobi", "YOASOBI") && !Shows("yoasobi", "Ado"), "one artist, any case");
    Check(Shows("Jim Yosef", "Jim Yosef x RIELL") && !Shows("Jim Yosef", "Jim"), "names with spaces, and part of a name");
    Check(Shows("ado, RIOT", "RIOT") && Shows("ado, RIOT", "Ado") && !Shows("ado, RIOT", "Polyphia"), "several artists");
    Check(!Shows("!ado, RIOT", "RIOT") && !Shows(" ! ado", "Ado") && Shows("!ado, RIOT", "Polyphia"), "hidden artists");
    Check(Shows("ナノウ", "ナノウ") && !Shows("ナノウ", "YOASOBI"), "other scripts");
    std::puts("All checks passed");
}

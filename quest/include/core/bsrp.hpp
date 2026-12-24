#pragma once
// Beat Saber Replay Plus. The layout is in docs/BSRP.md.
#include <string>
#include <utility>
#include <vector>

namespace HighSaber {
    /// Sections are a 4 letter id and its bytes.
    std::string WriteBsrp(std::vector<std::pair<std::string, std::string>> const& sections);
    /// One section of such a file. Empty when it isn't there or is damaged
    std::string ReadSection(std::string const& bsrp, std::string const& id);
}

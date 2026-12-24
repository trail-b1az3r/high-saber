#pragma once
// Which avatar the player wears, for the INFO section of a recording (docs/BSRP.md). Reads files: not for the main thread.
#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>

namespace HighSaber {
    /// The file's name without its ending, its size and its SHA-256: enough to know the model again, which isn't sent
    struct WornAvatar { std::string name; uint64_t bytes; std::string sha256; };

    /// From the folder of the CustomAvatars mod: settings.txt has "avatar=" and a file in Avatars, or nothing after it when none is worn
    std::optional<WornAvatar> FindAvatar(std::filesystem::path const& mod);

    /// In hex, as sha256sum has it. Empty when the file can't be read.
    std::string Sha256(std::filesystem::path const& file);
}

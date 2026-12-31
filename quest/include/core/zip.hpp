#pragma once
#include <string>
#include <vector>

namespace HighSaber {
    /// One file of a zip, or nothing when it is missing, damaged or longer than `longest`
    std::string Unzip(std::string const& zip, std::string const& wanted, size_t longest);

    struct ZipFile { std::string name; size_t size; };
    /// What a zip says it has in it, folders too
    std::vector<ZipFile> FilesOf(std::string const& zip);
}

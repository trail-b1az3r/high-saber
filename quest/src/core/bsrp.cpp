#include "core/bsrp.hpp"

#include <zlib.h>

#include <cstdint>
#include <stdexcept>

namespace HighSaber {
    static void Little(std::string& out, uint32_t value, int bytes) {
        for (int i = 0; i < bytes; i++) out.push_back(static_cast<char>(value >> (8 * i)));
    }

    std::string WriteBsrp(std::vector<std::pair<std::string, std::string>> const& sections) {
        std::string out = "BSRP";
        Little(out, 1, 1);
        Little(out, 0, 1);
        Little(out, sections.size(), 2);
        for (auto const& [id, raw] : sections) {
            if (id.size() != 4) throw std::invalid_argument("A section id is 4 letters.");
            auto bytes = reinterpret_cast<Bytef const*>(raw.data());
            uLongf length = compressBound(raw.size());
            std::string packed(length, '\0');
            if (compress2(reinterpret_cast<Bytef*>(packed.data()), &length, bytes, raw.size(), Z_DEFAULT_COMPRESSION) != Z_OK) length = raw.size();
            bool smaller = length < raw.size();
            packed.resize(smaller ? length : 0);
            out += id;
            Little(out, smaller ? 1 : 0, 1);
            Little(out, raw.size(), 4);
            Little(out, smaller ? packed.size() : raw.size(), 4);
            Little(out, crc32(0, bytes, raw.size()), 4);
            out += smaller ? packed : raw;
        }
        return out;
    }
}

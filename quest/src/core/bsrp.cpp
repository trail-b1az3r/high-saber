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

    std::string ReadSection(std::string const& bsrp, std::string const& id) {
        auto number = [&](size_t at) {
            uint32_t value = 0;
            for (int i = 0; i < 4; i++) value |= static_cast<uint32_t>(static_cast<unsigned char>(bsrp[at + i])) << (8 * i);
            return value;
        };
        // After the file's own 8 bytes: id, packing, size, packed size, checksum
        constexpr size_t Head = 17, Most = 64 * 1024 * 1024;
        for (size_t at = 8; at + Head <= bsrp.size();) {
            uint32_t size = number(at + 5), packed = number(at + 9);
            size_t from = at + Head;
            if (packed > bsrp.size() - from) return "";
            if (bsrp.compare(at, 4, id) != 0) {
                at = from + packed;
                continue;
            }
            if (!bsrp[at + 4]) return bsrp.substr(from, packed);
            if (size > Most) return "";
            std::string raw(size, '\0');
            uLongf length = size;
            if (uncompress(reinterpret_cast<Bytef*>(raw.data()), &length, reinterpret_cast<Bytef const*>(bsrp.data() + from), packed) != Z_OK || length != size) return "";
            return raw;
        }
        return "";
    }
}

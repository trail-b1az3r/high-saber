#include "core/avatar.hpp"

#include <array>
#include <bit>
#include <cstring>
#include <fstream>
#include <mutex>

namespace fs = std::filesystem;

namespace HighSaber {
    /// FIPS 180-4
    static constexpr std::array<uint32_t, 64> K{
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2};

    static void Take(std::array<uint32_t, 8>& state, unsigned char const* block) {
        std::array<uint32_t, 64> w;
        for (int i = 0; i < 16; i++) w[i] = uint32_t(block[i * 4]) << 24 | uint32_t(block[i * 4 + 1]) << 16 | uint32_t(block[i * 4 + 2]) << 8 | block[i * 4 + 3];
        for (int i = 16; i < 64; i++) {
            auto a = std::rotr(w[i - 15], 7) ^ std::rotr(w[i - 15], 18) ^ (w[i - 15] >> 3), b = std::rotr(w[i - 2], 17) ^ std::rotr(w[i - 2], 19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16] + a + w[i - 7] + b;
        }
        auto [a, b, c, d, e, f, g, h] = state;
        for (int i = 0; i < 64; i++) {
            auto one = h + (std::rotr(e, 6) ^ std::rotr(e, 11) ^ std::rotr(e, 25)) + ((e & f) ^ (~e & g)) + K[i] + w[i];
            auto two = (std::rotr(a, 2) ^ std::rotr(a, 13) ^ std::rotr(a, 22)) + ((a & b) ^ (a & c) ^ (b & c));
            h = g; g = f; f = e; e = d + one; d = c; c = b; b = a; a = one + two;
        }
        std::array<uint32_t, 8> const more{a, b, c, d, e, f, g, h};
        for (int i = 0; i < 8; i++) state[i] += more[i];
    }

    std::string Sha256(fs::path const& path) {
        std::ifstream file(path, std::ios::binary);
        if (!file) return "";
        std::array<uint32_t, 8> state{0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19};
        std::string part(1 << 16, '\0');
        uint64_t length = 0;
        for (;;) {
            file.read(part.data(), static_cast<std::streamsize>(part.size()));
            if (file.bad()) return "";
            size_t got = static_cast<size_t>(file.gcount()), at = 0;
            length += got;
            auto bytes = reinterpret_cast<unsigned char const*>(part.data());
            for (; at + 64 <= got; at += 64) Take(state, bytes + at);
            if (got == part.size()) continue;
            // The end: a one, zeros, and the length in bits
            std::array<unsigned char, 128> last{};
            size_t left = got - at, size = left < 56 ? 64 : 128;
            std::memcpy(last.data(), bytes + at, left);
            last[left] = 0x80;
            for (int i = 0; i < 8; i++) last[size - 1 - i] = static_cast<unsigned char>(length * 8 >> (8 * i));
            for (size_t i = 0; i < size; i += 64) Take(state, last.data() + i);
            break;
        }
        std::string hex;
        for (auto word : state) for (int i = 28; i >= 0; i -= 4) hex += "0123456789abcdef"[word >> i & 15];
        return hex;
    }

    std::optional<WornAvatar> FindAvatar(fs::path const& mod) {
        std::ifstream settings(mod / "settings.txt");
        std::string line, name;
        while (std::getline(settings, line)) if (line.starts_with("avatar=")) name = line.substr(7);
        while (!name.empty() && (name.back() == '\r' || name.back() == ' ')) name.pop_back();
        if (name.empty() || name.size() > 255 || name.find_first_of("/\\") != std::string::npos) return std::nullopt;
        auto const file = mod / "Avatars" / name;
        std::error_code error, wrong;
        auto const bytes = fs::file_size(file, error);
        auto const changed = fs::last_write_time(file, wrong);
        if (error || wrong) return std::nullopt;
        // Tens of megabytes, and mostly the same ones after every run
        static std::mutex reading;
        static struct { fs::path file; uint64_t bytes; fs::file_time_type changed; std::string sha256; } known;
        std::scoped_lock lock(reading);
        if (known.file != file || known.bytes != bytes || known.changed != changed) known = {file, bytes, changed, Sha256(file)};
        if (known.sha256.empty()) return std::nullopt;
        return WornAvatar{file.stem().string(), bytes, known.sha256};
    }
}

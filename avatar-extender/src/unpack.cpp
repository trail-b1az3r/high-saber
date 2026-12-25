#include <algorithm>
#include <array>
#include <stdexcept>

#include "bundle.hpp"

namespace AvatarExtender {
    [[noreturn]] static void Damaged() { throw std::runtime_error("the file is damaged"); }

    /// LZ4 without a frame
    std::vector<uint8_t> UnpackLz4(uint8_t const* from, size_t packed, size_t size) {
        std::vector<uint8_t> to(size);
        size_t at = 0, out = 0;
        auto next = [&] { if (at >= packed) Damaged(); return from[at++]; };
        auto longer = [&](size_t count) { if (count == 15) for (uint8_t more = 255; more == 255;) count += more = next(); return count; };
        while (at < packed) {
            uint8_t const token = next();
            size_t count = longer(token >> 4);
            if (count > packed - at || count > size - out) Damaged();
            std::copy_n(from + at, count, to.data() + out);
            at += count; out += count;
            if (at >= packed) break;
            size_t back = next(); back |= size_t(next()) << 8;
            count = longer(token & 15) + 4;
            if (back == 0 || back > out || count > size - out) Damaged();
            for (; count > 0; count--, out++) to[out] = to[out - back];
        }
        if (out != size) Damaged();
        return to;
    }

    namespace {
        /// LZMA1 with its five bytes of settings in front, after the LZMA specification
        struct Lzma {
            uint8_t const* from; size_t packed; std::vector<uint8_t> to;
            size_t at = 0;
            uint32_t range = 0xFFFFFFFF, code = 0;

            template <size_t N> struct Odds : std::array<uint16_t, N> { Odds() { this->fill(1024); } };
            struct Lengths { Odds<2> choice; std::array<Odds<8>, 16> low, mid; Odds<256> high; };

            uint8_t Next() { if (at >= packed) Damaged(); return from[at++]; }
            void Refill() { if (range < 0x1000000) { range <<= 8; code = code << 8 | Next(); } }
            int Bit(uint16_t& odds) {
                uint32_t const bound = (range >> 11) * odds;
                int got;
                if (code < bound) { range = bound; odds += (2048 - odds) >> 5; got = 0; } else { range -= bound; code -= bound; odds -= odds >> 5; got = 1; }
                Refill();
                return got;
            }
            uint32_t Tree(uint16_t* odds, int bits) { uint32_t m = 1; for (int i = 0; i < bits; i++) m = m << 1 | Bit(odds[m]); return m - (1u << bits); }
            uint32_t Reverse(uint16_t* odds, int bits) { uint32_t m = 1, value = 0; for (int i = 0; i < bits; i++) { uint32_t const b = Bit(odds[m]); m = m << 1 | b; value |= b << i; } return value; }
            uint32_t Direct(int bits) {
                uint32_t value = 0;
                while (bits--) { range >>= 1; uint32_t const b = code >= range; if (b) code -= range; value = value << 1 | b; Refill(); }
                return value;
            }
            uint32_t Length(Lengths& l, size_t place) { return !Bit(l.choice[0]) ? Tree(l.low[place].data(), 3) : !Bit(l.choice[1]) ? 8 + Tree(l.mid[place].data(), 3) : 16 + Tree(l.high.data(), 8); }

            void Run() {
                if (packed < 10 || from[0] >= 225) Damaged();
                int const lc = from[0] % 9, lp = from[0] / 9 % 5, pb = from[0] / 45;
                std::vector<uint16_t> literal(size_t(0x300) << (lc + lp), 1024);
                Odds<192> match, repeat0Long;
                Odds<12> repeat, repeat0, repeat1, repeat2;
                std::array<Odds<64>, 4> slots;
                Odds<16> aligned;
                Odds<128> special;
                Lengths matches, repeats;
                size_t out = 0, const_size = to.size();
                uint32_t r0 = 0, r1 = 0, r2 = 0, r3 = 0;
                int state = 0;
                at = 6;
                for (int i = 0; i < 4; i++) code = code << 8 | Next();
                while (out < const_size) {
                    size_t const place = out & ((size_t(1) << pb) - 1);
                    if (!Bit(match[(state << 4) + place])) {
                        uint32_t const before = out ? to[out - 1] : 0;
                        uint16_t* odds = literal.data() + 0x300 * (((out & ((size_t(1) << lp) - 1)) << lc) + (before >> (8 - lc)));
                        uint32_t symbol = 1;
                        if (state >= 7) {
                            uint32_t old = to[out - r0 - 1];
                            do {
                                uint32_t const m = old >> 7 & 1; old <<= 1;
                                uint32_t const b = Bit(odds[((1 + m) << 8) + symbol]);
                                symbol = symbol << 1 | b;
                                if (m != b) break;
                            } while (symbol < 0x100);
                        }
                        while (symbol < 0x100) symbol = symbol << 1 | Bit(odds[symbol]);
                        to[out++] = static_cast<uint8_t>(symbol);
                        state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                        continue;
                    }
                    size_t count;
                    if (Bit(repeat[state])) {
                        if (!out) Damaged();
                        if (!Bit(repeat0[state])) {
                            if (!Bit(repeat0Long[(state << 4) + place])) {
                                if (r0 >= out) Damaged();
                                state = state < 7 ? 9 : 11; to[out] = to[out - r0 - 1]; out++;
                                continue;
                            }
                        } else {
                            uint32_t distance;
                            if (!Bit(repeat1[state])) distance = r1;
                            else { if (!Bit(repeat2[state])) distance = r2; else { distance = r3; r3 = r2; } r2 = r1; }
                            r1 = r0; r0 = distance;
                        }
                        count = Length(repeats, place);
                        state = state < 7 ? 8 : 11;
                    } else {
                        r3 = r2; r2 = r1; r1 = r0;
                        count = Length(matches, place);
                        state = state < 7 ? 7 : 10;
                        uint32_t const slot = Tree(slots[std::min<size_t>(count, 3)].data(), 6);
                        if (slot < 4) r0 = slot;
                        else {
                            int const bits = int(slot >> 1) - 1;
                            uint32_t const start = (2 | (slot & 1)) << bits;
                            r0 = slot < 14 ? start + Reverse(special.data() + (start - slot), bits) : start + (Direct(bits - 4) << 4) + Reverse(aligned.data(), 4);
                        }
                        if (r0 == 0xFFFFFFFF) break;
                    }
                    if (r0 >= out) Damaged();
                    for (count += 2; count > 0 && out < const_size; count--, out++) to[out] = to[out - r0 - 1];
                }
                if (out != const_size) Damaged();
            }
        };
    }

    std::vector<uint8_t> UnpackLzma(uint8_t const* from, size_t packed, size_t size) {
        Lzma work{from, packed, std::vector<uint8_t>(size)};
        work.Run();
        return std::move(work.to);
    }
}

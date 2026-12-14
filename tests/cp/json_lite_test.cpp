// Portable tests for the credential provider's tiny JSON reader and frame codec. Build: see tests/cp/run.sh
#include "../../src/GlanceCredentialProvider/json_lite.h"
#include <cassert>
#include <cstdio>
#include <string>

using namespace glance;

static int failures = 0;
#define CHECK(c) do { if (!(c)) { std::printf("FAIL %s:%d %s\n", __FILE__, __LINE__, #c); failures++; } } while (0)

int main()
{
    {
        JsonObject o;
        const std::string U = std::string(1, 92) + "u"; // 92 = backslash; avoids writing the escape literally
        CHECK(ParseFlatJson("{\"kind\":\"result\",\"success\":true,\"reason\":\"Ok\",\"user\":\"logan\",\"domain\":\"LAPTOP\",\"password\":\"p" + U + "0022w\\\\x\"}", o));
        CHECK(o.GetString("kind") == "result");
        CHECK(o.GetBool("success") == true);
        CHECK(o.GetString("password") == "p\"w\\x");
        CHECK(o.GetString("missing").empty());
        CHECK(o.GetBool("missing") == false);
    }
    {
        JsonObject o; // ellipsis U+2026 -> UTF-8 E2 80 A6; surrogate pair U+1F600 -> F0 9F 98 80
        const std::string U = std::string(1, 92) + "u";
        CHECK(ParseFlatJson("{\"message\":\"Looking for you" + U + "2026\",\"e\":\"" + U + "d83d" + U + "de00\"}", o));
        CHECK(o.GetString("message") == "Looking for you\xE2\x80\xA6");
        CHECK(o.GetString("e") == "\xF0\x9F\x98\x80");
    }
    {
        JsonObject o; // whitespace, null, numbers, false
        CHECK(ParseFlatJson(" { \"a\" : null , \"b\":false, \"n\": -12.5e3, \"s\":\"x\\n\\t\" } ", o));
        CHECK(o.GetBool("b") == false);
        CHECK(o.Has("a"));
        CHECK(o.GetString("s") == "x\n\t");
    }
    {
        JsonObject o; // malformed input is rejected, never crashes
        CHECK(!ParseFlatJson("", o));
        CHECK(!ParseFlatJson("{", o));
        CHECK(!ParseFlatJson(R"({"a":"unterminated})", o));
        CHECK(!ParseFlatJson("{\"a\":\"\\u12\"}", o));
        CHECK(!ParseFlatJson(R"({"a":tru})", o));
        CHECK(!ParseFlatJson(R"({"a":{"nested":1}})", o));
        CHECK(!ParseFlatJson("{\"a\":\"" + std::string(1, 92) + "ud83d\"}", o)); // lone surrogate
        CHECK(!ParseFlatJson(R"({"a":1} trailing)", o));
    }
    {
        // Frame codec: 4-byte little-endian length + payload, capped.
        std::string framed = EncodeFrame("{\"type\":\"GetStatus\"}");
        CHECK(framed.size() == 4 + 20);
        CHECK((unsigned char)framed[0] == 20 && framed[1] == 0 && framed[2] == 0 && framed[3] == 0);
        uint32_t len = 0;
        CHECK(DecodeFrameLength(framed.data(), &len) && len == 20);
        const char big[4] = {0x01, 0x00, 0x01, 0x00}; // 65537 > cap
        CHECK(!DecodeFrameLength(big, &len));
    }
    std::printf(failures ? "%d FAILED\n" : "all passed\n", failures);
    return failures ? 1 : 0;
}

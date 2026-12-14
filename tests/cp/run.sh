#!/usr/bin/env bash
# Builds and runs the portable credential-provider tests with the host compiler.
set -euo pipefail
cd "$(dirname "$0")"
c++ -std=c++17 -Wall -Wextra -Werror -fsanitize=address,undefined -o /tmp/glance_json_lite_test json_lite_test.cpp ../../src/GlanceCredentialProvider/json_lite.cpp
/tmp/glance_json_lite_test

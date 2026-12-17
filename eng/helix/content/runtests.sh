#!/usr/bin/env bash

# First arg is always @targets.txt
targetsFile="${1#@}"

helixQueue="$3"
installPlaywright="$7"
testFilter="$8"

RESET="\033[0m"
RED="\033[0;31m"
YELLOW="\033[0;33m"
MAGENTA="\033[0;95m"
DIR="$( cd "$( dirname "${BASH_SOURCE[0]}" )" && pwd )"

export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

# Avoid https://github.com/dotnet/aspnetcore/issues/41937 in current session.
unset ASPNETCORE_ENVIRONMENT

export PATH="$PATH:$DIR:$DIR/node/bin"

# Set playwright stuff
export PLAYWRIGHT_BROWSERS_PATH="$DIR/ms-playwright"
# Playwright runs its driver with the Node.js that its package ships for each platform, which the payload doesn't
# always keep executable: the test's and HelixTestRunner's, which installs the browsers.
for playwrightNode in "$DIR"/.playwright/node/*/node "$HELIX_CORRELATION_PAYLOAD"/HelixTestRunner/.playwright/node/*/node; do
    if [ -f "$playwrightNode" ] && [ ! -x "$playwrightNode" ]; then
        echo "chmod +x $playwrightNode"
        chmod +x "$playwrightNode"
    fi
done

RESET="\033[0m"
RED="\033[0;31m"
YELLOW="\033[0;33m"
MAGENTA="\033[0;95m"

echo

if [ -e /proc/self/coredump_filter ]; then
  # Include memory in private and shared file-backed mappings in the dump.
  # This ensures that we can see disassembly from our shared libraries when
  # inspecting the contents of the dump. See 'man core' for details.
  echo -n 0x3F > /proc/self/coredump_filter
fi

# dotnet-install.sh seems to affect the Linux filesystem and causes test flakiness unless we sync the filesystem before running tests
sync

exit_code=0

echo "Running tests: dotnet $HELIX_CORRELATION_PAYLOAD/HelixTestRunner/HelixTestRunner.dll --targets-file $targetsFile --runtime $2 --queue $helixQueue --arch $4 --quarantined $5 --helixTimeout $6 --playwright $installPlaywright --filter $testFilter"
dotnet $HELIX_CORRELATION_PAYLOAD/HelixTestRunner/HelixTestRunner.dll --targets-file "$targetsFile" --runtime "$2" --queue "$helixQueue" --arch "$4" --quarantined "$5" --helixTimeout "$6" --playwright "$installPlaywright" --filter "$testFilter"
exit_code=$?
echo "Finished tests...exit_code=$exit_code"

exit $exit_code

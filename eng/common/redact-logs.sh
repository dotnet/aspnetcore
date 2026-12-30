#!/usr/bin/env bash

# Redacts secrets from all binlogs under the input path, in place.
#
# Usage: redact-logs.sh --input <path> [--binlog-tool-version <version>] [--tokens-file <path>]
#                       [--package-feed <url>] [token ...]

show_usage() {
  echo "Usage: redact-logs.sh --input <path> [options] [token ...]"
  echo "  --input <path>                 Directory containing binlogs to redact (searched recursively)"
  echo "  --binlog-tool-version <value>  Version of the binlogtool package (default: 1.0.34)"
  echo "  --tokens-file <path>           File with additional strings to redact, one per line ('# ' comments ignored)"
  echo "  --package-feed <url>           Feed used to install binlogtool"
}

missing_option_value() {
  echo "Missing value for '$1'." >&2
  show_usage >&2
  exit 2
}

set -o pipefail

source="${BASH_SOURCE[0]}"

# resolve $source until the file is no longer a symlink
while [[ -h "$source" ]]; do
  scriptroot="$( cd -P "$( dirname "$source" )" && pwd )"
  source="$(readlink "$source")"
  # if $source was a relative symlink, we need to resolve it relative to the path where the
  # symlink file was located
  [[ $source != /* ]] && source="$scriptroot/$source"
done
scriptroot="$( cd -P "$( dirname "$source" )" && pwd )"

input_path=''
binlog_tool_version='1.0.34'
tokens_file=''
package_feed='https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json'
tokens=()

while (($# > 0)); do
  lowerI="$(echo "$1" | tr "[:upper:]" "[:lower:]")"
  case $lowerI in
    --input|-inputpath)
      (($# >= 2)) && [[ -n "$2" ]] || missing_option_value "$1"
      input_path=$2
      shift 2
      ;;
    --binlog-tool-version|-binlogtoolversion)
      (($# >= 2)) && [[ -n "$2" ]] || missing_option_value "$1"
      binlog_tool_version=$2
      shift 2
      ;;
    --tokens-file|-tokensfilepath)
      (($# >= 2)) && [[ -n "$2" ]] || missing_option_value "$1"
      tokens_file=$2
      shift 2
      ;;
    --package-feed|-packagefeed)
      (($# >= 2)) && [[ -n "$2" ]] || missing_option_value "$1"
      package_feed=$2
      shift 2
      ;;
    --help|-h)
      show_usage
      exit 0
      ;;
    *)
      tokens+=("$1")
      shift 1
      ;;
  esac
done

if [[ -z "$input_path" ]]; then
  echo "Missing required parameter '--input <path>'" >&2
  show_usage
  exit 1
fi

if [[ ! -d "$input_path" ]]; then
  echo "No binlogs found under '$input_path'. Nothing to redact."
  exit 0
fi
binlog=$(find -H "$input_path" -type f -name '*.binlog' -print -quit) || exit 1
if [[ -z "$binlog" ]]; then
  echo "No binlogs found under '$input_path'. Nothing to redact."
  exit 0
fi

# Resolve to an absolute path since the tool is run from the tool manifest directory.
input_path="$(cd "$input_path" && pwd)"
if [[ -n "$tokens_file" && -f "$tokens_file" ]]; then
  tokens_file="$(cd "$(dirname "$tokens_file")" && pwd)/$(basename "$tokens_file")"
fi


# Since this script doesn't necessarily execute in the same step that ran the
# build.ps1/sh script this variable isn't automatically set.
ci=true
disable_configure_toolset_import=1
. "$scriptroot/tools.sh" || exit $?

InitializeDotNetCli true || exit $?
dotnet="$_InitializeDotNetCli/dotnet"

package_name='binlogtool'

tool_list=$("$dotnet" tool list -g) || exit $?
if grep -qi "$package_name" <<< "$tool_list"; then
  "$dotnet" tool uninstall "$package_name" -g || exit $?
fi

tool_path="$scriptroot/../../.tools"
mkdir -p "$tool_path"
cd "$tool_path" || exit 1

echo "Installing Binlog redactor CLI..."
if [[ ! -f "$tool_path/dotnet-tools.json" && ! -f "$tool_path/.config/dotnet-tools.json" ]]; then
  "$dotnet" new tool-manifest || exit $?
fi
"$dotnet" tool install "$package_name" --local --source "$package_feed" -v minimal --version "$binlog_tool_version" || exit $?

if [[ -n "$tokens_file" && -f "$tokens_file" ]]; then
  [[ -r "$tokens_file" ]] || { echo "Cannot read tokens file '$tokens_file'." >&2; exit 1; }
  echo "Adding additional sensitive data for redaction from file: $tokens_file"
  if ! {
    while IFS= read -r line || [[ -n "$line" ]]; do
      line="$(echo "$line" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')" || exit 1
      if [[ "$line" == "# "* ]]; then
        continue
      fi
      tokens+=("$line")
    done < "$tokens_file"
  }; then
    echo "Failed to read tokens file '$tokens_file'." >&2
    exit 1
  fi
fi

redact_args=()
for token in ${tokens[@]+"${tokens[@]}"}; do
  if [[ "$token" =~ ^\$\(.*\)$ ]]; then
    echo "Ignoring token $token as it is probably unexpanded AzDO variable"
  elif [[ -n "$token" ]]; then
    redact_args+=("-p:$token")
  fi
done

if "$dotnet" binlogtool redact --input:"$input_path" --recurse --in-place ${redact_args[@]+"${redact_args[@]}"}; then
  :
else
  exit_code=$?
  Write-PipelineTelemetryError -category 'Redactor' -type 'warning' "Problems using Redactor tool (exit code: $exit_code). Binlogs may be published without redaction."
  exit "$exit_code"
fi

echo 'done.'

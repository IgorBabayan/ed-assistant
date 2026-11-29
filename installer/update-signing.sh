#!/usr/bin/env bash
# Update signing helpers for CI. Needs only openssl (present on the ubuntu, windows and macos runners).
#
#   update-signing.sh public-key
#       Prints $UPDATE_PUBLIC_KEY as single-line base64 DER (SubjectPublicKeyInfo).
#       That value is baked into release builds: dotnet publish -p:UpdatePublicKey=<value>
#
#   update-signing.sh sign <dir>
#       Signs every file in <dir> with $UPDATE_SIGNING_KEY into <file>.sig
#       (SHA-256; PKCS#1 v1.5 for RSA, DER-encoded ECDSA for EC keys), then verifies
#       each signature against $UPDATE_PUBLIC_KEY so a mismatched key pair fails the build.
#
# Both secrets may be PEM, base64 of PEM, or base64 of DER. Supported keys: RSA (>= 2048 bit) or EC.
set -euo pipefail

die() { echo "::error::$*" >&2; exit 1; }

TMP_ROOT=${RUNNER_TEMP:-${TMPDIR:-/tmp}}
# windows-latest runs this in Git Bash, where RUNNER_TEMP is a D:\... path
command -v cygpath > /dev/null 2>&1 && TMP_ROOT=$(cygpath -u "$TMP_ROOT")
WORK=$(mktemp -d "$TMP_ROOT/update-signing.XXXXXX")
trap 'rm -rf "$WORK"' EXIT
umask 077

# $1 = secret value, $2 = output PEM file, $3 = "private" | "public"
to_pem() {
  local value=$1 out=$2 kind=$3 pubin=() name=UPDATE_SIGNING_KEY
  if [ "$kind" = public ]; then pubin=(-pubin); name=UPDATE_PUBLIC_KEY; fi
  value=$(printf '%s' "$value" | tr -d '\r')

  if ! printf '%s' "$value" | grep -q -- '-----BEGIN'; then
    # Not PEM: base64 of PEM or of DER
    printf '%s' "$value" | tr -d ' \n\t' | openssl base64 -d -A > "$WORK/decoded" 2>/dev/null \
      || die "$name is neither PEM nor base64"
    if grep -q -- '-----BEGIN' "$WORK/decoded"; then
      value=$(tr -d '\r' < "$WORK/decoded")
    else
      openssl pkey "${pubin[@]}" -inform DER -in "$WORK/decoded" -out "$out" 2>/dev/null \
        || die "$name is not a valid $kind key"
      return
    fi
  fi

  printf '%s\n' "$value" > "$WORK/raw.pem"
  # Normalizes PKCS#1 / SEC1 / PKCS#8 to PKCS#8 / SubjectPublicKeyInfo
  if [ "$kind" = public ]; then
    openssl pkey -pubin -in "$WORK/raw.pem" -out "$out" 2>/dev/null \
      || openssl rsa -RSAPublicKey_in -in "$WORK/raw.pem" -pubout -out "$out" 2>/dev/null \
      || die "UPDATE_PUBLIC_KEY is not a valid public key"
  else
    openssl pkey -in "$WORK/raw.pem" -out "$out" 2>/dev/null \
      || die "UPDATE_SIGNING_KEY is not a valid (unencrypted) private key"
  fi
}

public_key_b64() {
  [ -n "${UPDATE_PUBLIC_KEY:-}" ] || die "UPDATE_PUBLIC_KEY secret is not set"
  to_pem "$UPDATE_PUBLIC_KEY" "$WORK/public.pem" public
  openssl pkey -pubin -in "$WORK/public.pem" -outform DER -out "$WORK/public.der"
  openssl base64 -A -in "$WORK/public.der" | tr -d '\r\n'
}

check_key_type() {
  local text bits
  text=$(openssl pkey -in "$1" -noout -text 2>/dev/null)
  if printf '%s' "$text" | grep -qiE 'ED25519|ED448|X25519|X448'; then
    # .NET's built-in crypto can't verify EdDSA
    die "Ed25519/Ed448 keys are not supported; use RSA (>= 2048 bit) or EC P-256"
  elif printf '%s' "$text" | grep -q 'modulus:'; then
    bits=$(printf '%s' "$text" | head -n 1 | grep -oE '[0-9]+' | head -n 1)
    [ "${bits:-0}" -ge 2048 ] || die "RSA signing key must be at least 2048 bits (got ${bits:-?})"
  elif ! printf '%s' "$text" | grep -qE 'ASN1 OID|NIST CURVE'; then
    die "Unsupported signing key type; use RSA (>= 2048 bit) or EC P-256"
  fi
}

sign_dir() {
  local dir=${1:?usage: update-signing.sh sign <dir>}
  [ -d "$dir" ] || die "$dir is not a directory"
  [ -n "${UPDATE_SIGNING_KEY:-}" ] || die "UPDATE_SIGNING_KEY secret is not set"

  to_pem "$UPDATE_SIGNING_KEY" "$WORK/private.pem" private
  check_key_type "$WORK/private.pem"

  # The key pair must match: otherwise every installed app would reject the update
  public_key_b64 > "$WORK/expected.b64"
  openssl pkey -in "$WORK/private.pem" -pubout -outform DER -out "$WORK/derived.der"
  [ "$(openssl base64 -A -in "$WORK/derived.der")" = "$(cat "$WORK/expected.b64")" ] \
    || die "UPDATE_SIGNING_KEY does not match UPDATE_PUBLIC_KEY"

  local count=0 file
  shopt -s nullglob
  for file in "$dir"/*; do
    [ -f "$file" ] || continue
    case "$file" in *.sig) continue ;; esac

    openssl dgst -sha256 -sign "$WORK/private.pem" -out "$file.sig" "$file"
    openssl dgst -sha256 -verify "$WORK/public.pem" -signature "$file.sig" "$file" > /dev/null \
      || die "Signature check failed for $(basename "$file")"
    echo "Signed $(basename "$file")"
    count=$((count + 1))
  done

  [ "$count" -gt 0 ] || die "No files to sign in $dir"
}

case "${1:-}" in
  public-key) public_key_b64 ;;
  sign) sign_dir "${2:-}" ;;
  *) echo "usage: $0 public-key | sign <dir>" >&2; exit 2 ;;
esac

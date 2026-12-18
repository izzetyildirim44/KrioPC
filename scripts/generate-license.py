"""
KrioPC Commercial License Key Generator (ECDSA P-256)
Requires local private key at private-keys/license-private.pem (NEVER commit private-keys/).

Examples:
  # Single PC lifetime license:
  python scripts/generate-license.py --hwid ABCD-1234-5678-EF90 --owner "Ataturk Ortaokulu"

  # School / Site 1-year unlimited PC license:
  python scripts/generate-license.py --hwid "*" --owner "Ataturk Ortaokulu" --days 365
"""
import argparse
import base64
import datetime
import json
import os
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec, utils


def b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def main():
    parser = argparse.ArgumentParser(description="Generate a signed KrioPC license key.")
    parser.add_argument("--hwid", required=True, help="Target Hardware ID (XXXX-XXXX-XXXX-XXXX) or '*' for school site license")
    parser.add_argument("--owner", required=True, help="Licensee / School / Customer name")
    parser.add_argument("--days", type=int, default=0, help="Validity in days (0 = lifetime)")
    parser.add_argument(
        "--key",
        default=os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "private-keys", "license-private.pem"),
        help="Path to ECDSA P-256 private key PEM",
    )
    args = parser.parse_args()

    if not os.path.exists(args.key):
        raise SystemExit(f"Private key not found: {args.key}")

    with open(args.key, "rb") as f:
        private_key = serialization.load_pem_private_key(f.read(), password=None)

    now = datetime.datetime.now(datetime.timezone.utc)
    expires = (now + datetime.timedelta(days=args.days)).isoformat().replace("+00:00", "Z") if args.days > 0 else None

    payload = {
        "hwid": args.hwid.strip().upper(),
        "owner": args.owner.strip(),
        "expiresUtc": expires,
        "issuedUtc": now.isoformat().replace("+00:00", "Z"),
    }
    payload_bytes = json.dumps(payload, separators=(",", ":"), ensure_ascii=False).encode("utf-8")

    der_sig = private_key.sign(payload_bytes, ec.ECDSA(hashes.SHA256()))
    r, s = utils.decode_dss_signature(der_sig)
    p1363_sig = r.to_bytes(32, "big") + s.to_bytes(32, "big")

    license_key = f"KRIOPC1.{b64url(payload_bytes)}.{b64url(p1363_sig)}"
    print("\n=== KrioPC License Key ===")
    print(f"Owner   : {payload['owner']}")
    print(f"HWID    : {payload['hwid']}")
    print(f"Expires : {expires or 'Lifetime'}")
    print(f"\n{license_key}\n")


if __name__ == "__main__":
    main()

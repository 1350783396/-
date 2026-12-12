#!/usr/bin/env python3
"""
Offline HMAC-SHA256 License Key Generator for EcommerceReconciliation.
Usage:
    python scripts/keygen.py <MACHINE_CODE>
Example:
    python scripts/keygen.py A1B2-C3D4-E5F6-7890
"""
import hashlib
import hmac
import sys

SECRET_KEY = b"ECOM-RECON-2026-HMAC-SECRET-KEY-V1"


def generate_key(machine_code: str) -> str:
    normalized = machine_code.strip().upper()
    msg = f"RECON-PRO|{normalized}".encode("utf-8")
    digest = hmac.new(SECRET_KEY, msg, hashlib.sha256).hexdigest().upper()[:20]
    return f"PRO-{digest[0:5]}-{digest[5:10]}-{digest[10:15]}-{digest[15:20]}"


def main() -> int:
    if len(sys.argv) < 2:
        machine_code = input("请输入机器码 (例如 A1B2-C3D4-E5F6-7890): ").strip()
    else:
        machine_code = sys.argv[1]

    if not machine_code:
        print("错误：机器码不能为空", file=sys.stderr)
        return 1

    key = generate_key(machine_code)
    print(f"机器码: {machine_code.strip().upper()}")
    print(f"激活卡密: {key}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

#!/usr/bin/env python3
"""Vérifie qu'un exe signé (Authenticode) est exactement un exe non signé, plus une signature, et rien d'autre.

Utilisation :
  authenticode-same.py NON_SIGNE SIGNE           → code 0 si c'est le même fichier, 1 sinon (avec l'explication)
  authenticode-same.py NON_SIGNE SIGNE --copy    → en plus, remplace NON_SIGNE par SIGNE (désinstalleur, voir installer/unpark.nsi)

Signer un exe ne change que trois choses : la somme de contrôle de l'en-tête, l'entrée « table des certificats »
de l'en-tête, et la fin du fichier (bourrage de 0 à 7 octets nuls, puis la signature). Tout le reste doit être identique
octet pour octet : c'est ce qui est contrôlé ici. Aucune bibliothèque : seulement la bibliothèque standard de Python.
"""
import shutil
import struct
import sys


def pe_layout(data, name):
    """Renvoie (position de la somme de contrôle, position de l'entrée « sécurité », (début, taille) de la signature)."""
    if len(data) < 0x40 or data[:2] != b"MZ":
        raise ValueError(f"{name} n'est pas un exe Windows")
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        raise ValueError(f"{name} : en-tête PE introuvable")
    opt = pe + 24
    magic = struct.unpack_from("<H", data, opt)[0]
    if magic == 0x10B:      # PE32 (désinstalleur NSIS)
        dirs = opt + 96
    elif magic == 0x20B:    # PE32+ (Unpark.exe, 64 bits)
        dirs = opt + 112
    else:
        raise ValueError(f"{name} : en-tête facultatif inconnu ({magic:#x})")
    count = struct.unpack_from("<I", data, dirs - 4)[0]
    if count < 5:
        raise ValueError(f"{name} : pas d'entrée « table des certificats »")
    security = dirs + 4 * 8
    start, size = struct.unpack_from("<II", data, security)
    return opt + 64, security, (start, size)


def compare(unsigned, signed):
    """None si SIGNE = NON_SIGNE + signature, sinon la raison."""
    u_check, u_sec, (u_start, u_size) = pe_layout(unsigned, "le fichier non signé")
    s_check, s_sec, (s_start, s_size) = pe_layout(signed, "le fichier signé")
    if u_start or u_size:
        return "le fichier « non signé » contient déjà une signature"
    if not s_start or not s_size:
        return "le fichier « signé » ne contient pas de signature"
    if (u_check, u_sec) != (s_check, s_sec):
        return "les en-têtes des deux fichiers ne sont pas au même endroit"
    if s_start + s_size != len(signed):
        return "la signature n'est pas à la fin du fichier signé"
    if s_start < len(unsigned) or s_start - len(unsigned) > 7 or s_start % 8:
        return "la signature ne suit pas directement le contenu du fichier non signé"
    if signed[len(unsigned):s_start].strip(b"\0"):
        return "des octets non nuls précèdent la signature"

    def masked(data):
        b = bytearray(data[:len(unsigned)])
        b[u_check:u_check + 4] = b"\0" * 4
        b[u_sec:u_sec + 8] = b"\0" * 8
        return bytes(b)

    if masked(unsigned) != masked(signed):
        return "le contenu diffère (ce n'est pas le même fichier signé)"
    return None


def main(argv):
    if len(argv) not in (3, 4) or (len(argv) == 4 and argv[3] != "--copy"):
        print(__doc__.strip(), file=sys.stderr)
        return 2
    unsigned_path, signed_path = argv[1], argv[2]
    try:
        with open(unsigned_path, "rb") as f:
            unsigned = f.read()
        with open(signed_path, "rb") as f:
            signed = f.read()
        reason = compare(unsigned, signed)
    except (OSError, ValueError, struct.error) as e:
        reason = str(e)
    if reason:
        print(f"✗ {signed_path} n'est pas {unsigned_path} signé : {reason}.", file=sys.stderr)
        return 1
    if len(argv) == 4:
        shutil.copyfile(signed_path, unsigned_path)
    print(f"✓ {signed_path} = {unsigned_path} + signature Authenticode")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))

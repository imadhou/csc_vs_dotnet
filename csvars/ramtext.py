#!/usr/bin/env python3
"""
ramtext - read the RAM of a running program and turn the bytes into text.

  python ramtext.py --demo                  safe self-test, start here
  python ramtext.py --list notepad          find a program's PID
  python ramtext.py 1234                    save the text in PID 1234 to a file
  python ramtext.py --all-programs          save the text of every program
  python ramtext.py 1234 --out result.txt   choose the file name
  python ramtext.py 1234 --find hello       only text containing "hello"
  python ramtext.py 1234 --bits             add the raw binary to the file
  python ramtext.py 1234 --console          print instead of saving
  python ramtext.py --file memory.dmp       read a saved dump (any OS)

Read-only: it never writes to another program's memory.
Works on Windows and Linux, Python 3.8+, no packages to install.
Use it only on computers and programs you are allowed to inspect. The output
can contain private data (messages, passwords), so be careful sharing it.
"""

import argparse
import csv
import os
import re
import subprocess
import sys
import time

CHUNK = 4 * 1024 * 1024   # bytes of memory handled at a time
OVERLAP = 64 * 1024       # extra bytes read so text crossing a chunk survives
PAGE = 4096


# ---------------------------------------------------------------- memory ----

class LinuxMemory:
    """Linux exposes each process's memory as the file /proc/PID/mem."""

    def __init__(self, pid):
        self.pid = pid
        self.fd = os.open(f"/proc/{pid}/mem", os.O_RDONLY)

    def regions(self, everything):
        with open(f"/proc/{self.pid}/maps") as maps:
            for line in maps:
                parts = line.split(maxsplit=5)
                perms = parts[1]
                name = parts[5].strip() if len(parts) > 5 else ""
                if "r" not in perms or name.startswith(("[v", "/dev/")):
                    continue
                if not everything and "w" not in perms:
                    continue
                start, end = (int(x, 16) for x in parts[0].split("-"))
                yield start, end - start

    def read(self, address, size):
        try:
            return os.pread(self.fd, size, address)
        except (OSError, OverflowError):
            return b""

    def close(self):
        os.close(self.fd)


class WindowsMemory:
    """Windows provides VirtualQueryEx (map) and ReadProcessMemory (read)."""

    def __init__(self, pid):
        import ctypes
        from ctypes import wintypes

        class RegionInfo(ctypes.Structure):
            _fields_ = [
                ("BaseAddress", ctypes.c_void_p),
                ("AllocationBase", ctypes.c_void_p),
                ("AllocationProtect", wintypes.DWORD),
                ("RegionSize", ctypes.c_size_t),
                ("State", wintypes.DWORD),
                ("Protect", wintypes.DWORD),
                ("Type", wintypes.DWORD),
            ]

        self.ct, self.RegionInfo = ctypes, RegionInfo
        k = self.k = ctypes.WinDLL("kernel32", use_last_error=True)
        k.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
        k.OpenProcess.restype = wintypes.HANDLE
        k.VirtualQueryEx.argtypes = [wintypes.HANDLE, ctypes.c_void_p,
                                     ctypes.POINTER(RegionInfo), ctypes.c_size_t]
        k.VirtualQueryEx.restype = ctypes.c_size_t
        k.ReadProcessMemory.argtypes = [wintypes.HANDLE, ctypes.c_void_p,
                                        ctypes.c_void_p, ctypes.c_size_t,
                                        ctypes.POINTER(ctypes.c_size_t)]
        k.ReadProcessMemory.restype = wintypes.BOOL
        k.CloseHandle.argtypes = [wintypes.HANDLE]

        # PROCESS_QUERY_INFORMATION | PROCESS_VM_READ: no write access asked.
        self.handle = k.OpenProcess(0x0400 | 0x0010, False, pid)
        if not self.handle:
            code = ctypes.get_last_error()
            if code == 5:
                raise PermissionError("access denied")
            if code == 87:
                raise ProcessLookupError("no such process")
            raise ctypes.WinError(code)

    def regions(self, everything):
        info, address = self.RegionInfo(), 0
        while self.k.VirtualQueryEx(self.handle, address, self.ct.byref(info),
                                    self.ct.sizeof(info)):
            base, size = info.BaseAddress or 0, info.RegionSize
            committed = info.State == 0x1000
            blocked = info.Protect & 0x101          # no-access or guard page
            writable = info.Protect & 0xCC          # any writable protection
            if committed and not blocked and (everything or writable):
                yield base, size
            address = base + size
            if address >= 1 << (self.ct.sizeof(self.ct.c_void_p) * 8):
                break

    def read(self, address, size):
        buffer = self.ct.create_string_buffer(size)
        done = self.ct.c_size_t()
        self.k.ReadProcessMemory(self.handle, address, buffer, size,
                                 self.ct.byref(done))
        return buffer.raw[:done.value]

    def close(self):
        self.k.CloseHandle(self.handle)


class FileMemory:
    """A saved memory dump, or any other binary file."""

    def __init__(self, path):
        self.f = open(path, "rb")

    def regions(self, everything):
        yield 0, os.fstat(self.f.fileno()).st_size

    def read(self, address, size):
        self.f.seek(address)
        return self.f.read(size)

    def close(self):
        self.f.close()


def open_process(pid):
    if sys.platform == "win32":
        return WindowsMemory(pid)
    if sys.platform.startswith("linux"):
        return LinuxMemory(pid)
    sys.exit("Reading live memory works on Windows and Linux only. "
             "On this system you can still use --file.")


def read_block(memory, address, size):
    """Read a block; pages that can't be read become zeros."""
    data = memory.read(address, size)
    if len(data) == size:
        return data
    pages = [data]
    position = len(data)
    while position < size:
        want = min(PAGE - (address + position) % PAGE, size - position)
        pages.append(memory.read(address + position, want).ljust(want, b"\0"))
        position += want
    return b"".join(pages)


# ------------------------------------------------------------ bytes -> text -

def make_patterns(minimum):
    """Programs mostly store text as UTF-8 (1 byte per plain letter) or as
    UTF-16 (2 bytes per letter, the usual choice on Windows)."""
    n = str(minimum).encode()
    utf8 = (rb"(?:[\x20-\x7e\t]"                # plain ASCII
            rb"|\xc2[\xa0-\xbf]|[\xc3-\xc5][\x80-\xbf]"   # accented letters
            rb"|\xe2\x80[\x90-\xa6]|\xe2\x82\xac)"        # quotes, dashes, euro
            rb"{" + n + rb",}")
    utf16 = rb"(?:[\x20-\x7e\xa0-\xff\t]\x00){" + n + rb",}"
    return [("utf-8", re.compile(utf8)), ("utf-16-le", re.compile(utf16))]


def looks_like_text(text):
    """Random bytes sometimes form 'text' like '@#$x!^'. Drop most of those."""
    good = sum(c.isalnum() or c == " " for c in text)
    return good / len(text) >= 0.7 and any(c.isalpha() for c in text)


def extract(memory, minimum, everything=False, raw=False):
    """Yield (address, encoding, original bytes, text)."""
    patterns = make_patterns(minimum)
    for start, size in memory.regions(everything):
        finished = {name: start for name, _ in patterns}
        for offset in range(0, size, CHUNK):
            base = start + offset
            block = read_block(memory, base, min(CHUNK + OVERLAP, size - offset))
            for name, pattern in patterns:
                for m in pattern.finditer(block, max(0, finished[name] - base)):
                    if m.start() >= CHUNK:
                        break               # the next chunk will report it
                    finished[name] = base + m.end()
                    text = m.group().decode(name)
                    if raw or looks_like_text(text):
                        yield base + m.start(), name, m.group(), text


# ------------------------------------------------------------------ output --

def show_bits(data, encoding, characters=8):
    """Show how the first few characters go from binary to hex to text."""
    width = 2 if encoding == "utf-16-le" else 1
    sample = data[:characters * width]
    lines = []
    for i in range(0, len(sample), width):
        unit = sample[i:i + width]
        if width == 1 and unit[0] >= 0x80:
            char = "(part of an accented character)"
        else:
            char = repr(unit.decode(encoding))
        bits = " ".join(f"{b:08b}" for b in unit)
        lines.append(f"      {bits}  =  {unit.hex(' ')}  =  {char}")
    if len(data) > len(sample):
        lines.append("      ...")
    return "\n".join(lines)


def results(memory, args):
    """Yield one ready-to-print entry per different text."""
    seen = set()
    for address, name, data, text in extract(memory, args.min, args.all, args.raw):
        if text in seen or (args.find and args.find.lower() not in text.lower()):
            continue
        seen.add(text)
        entry = f"0x{address:012x}  [{name}]  {text}"
        yield entry + "\n" + show_bits(data, name) if args.bits else entry
        if args.limit and len(seen) >= args.limit:
            return


def processes():
    if sys.platform == "win32":
        result = subprocess.run(["tasklist", "/fo", "csv", "/nh"],
                                capture_output=True, text=True, errors="replace")
        for row in csv.reader(result.stdout.splitlines()):
            if len(row) > 1 and row[1].isdigit():
                yield int(row[1]), row[0]
    elif sys.platform.startswith("linux"):
        for pid in sorted(int(p) for p in os.listdir("/proc") if p.isdigit()):
            try:
                with open(f"/proc/{pid}/comm") as f:
                    yield pid, f.read().strip()
            except OSError:
                pass                        # it closed while we were looking
    else:
        sys.exit("--list works on Windows and Linux only.")


def demo():
    """Start a small program holding two secret texts, then find them."""
    child_code = (
        "import os, sys\n"
        "a = bytearray('!8-ftu ni MAR ruoy morf olleH'[::-1].encode('utf-8'))\n"
        "b = bytearray('!61-ftu ni MAR ruoy morf olleH'[::-1].encode('utf-16-le'))\n"
        "print(os.getpid(), flush=True)\n"
        "sys.stdin.read()\n")
    child = subprocess.Popen([sys.executable, "-c", child_code], text=True,
                             stdin=subprocess.PIPE, stdout=subprocess.PIPE)
    try:
        pid = int(child.stdout.readline())
        print(f"Started a test program (PID {pid}). Reading its memory...\n")
        memory = open_process(pid)
        found = set()
        for address, name, data, text in extract(memory, 6):
            if "Hello from your RAM" in text and name not in found:
                found.add(name)
                print(f"0x{address:012x}  [{name}]  {text}")
                print(show_bits(data, name) + "\n")
        memory.close()
    finally:
        child.stdin.close()
        child.wait()
    if len(found) < 2:
        sys.exit("Demo FAILED: the test text was not found.")
    print("Demo passed: both texts were found.")


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(errors="replace")
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("pid", type=int, nargs="?", help="process ID to read")
    p.add_argument("--demo", action="store_true", help="run the self-test")
    p.add_argument("--list", nargs="?", const="", metavar="NAME",
                   help="list running programs, optionally filtered by name")
    p.add_argument("--file", help="read a dump file instead of live memory")
    p.add_argument("--find", metavar="WORD", help="only show text containing WORD")
    p.add_argument("--bits", action="store_true", help="show the raw binary too")
    p.add_argument("--min", type=int, default=6, help="shortest text to keep (default 6)")
    p.add_argument("--limit", type=int, help="stop after this many results per program")
    p.add_argument("--out", help="file to save to (default: ramtext_DATE_TIME.txt)")
    p.add_argument("--console", action="store_true", help="print instead of saving")
    p.add_argument("--all-programs", action="store_true",
                   help="read every running program we have access to")
    p.add_argument("--all", action="store_true",
                   help="also scan read-only memory (program code, libraries)")
    p.add_argument("--raw", action="store_true", help="keep gibberish as well")
    args = p.parse_args()

    if args.demo:
        return demo()
    if args.list is not None:
        for pid, name in processes():
            if args.list.lower() in name.lower():
                print(f"{pid:>8}  {name}")
        return
    if (args.pid is not None) + (args.file is not None) + args.all_programs != 1:
        p.error("give one PID, --all-programs or --file (try --list or --demo)")
    if args.out and args.console:
        p.error("use either --out or --console, not both")
    if args.min < 1:
        p.error("--min must be at least 1")
    if args.limit is not None and args.limit < 1:
        p.error("--limit must be at least 1")

    if args.all_programs:
        targets = [(pid, name) for pid, name in processes() if pid != os.getpid()]
    else:
        # Open now, so a wrong PID or file name fails before a file is created.
        try:
            memory = FileMemory(args.file) if args.file else open_process(args.pid)
        except PermissionError:
            sys.exit("Access denied. Run the terminal as administrator (Windows) or "
                     "use sudo (Linux). Some protected programs stay unreadable.")
        except (ProcessLookupError, FileNotFoundError):
            sys.exit("Not found: check the PID or the file name.")

    path = None
    if args.console:
        out = sys.stdout
    else:
        path = os.path.abspath(args.out or time.strftime("ramtext_%Y%m%d_%H%M%S.txt"))
        # 0o600: on Linux, only you can open the new file (it may hold secrets).
        fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        out = open(fd, "w", encoding="utf-8")
        print("Collecting, please wait (Ctrl+C stops and keeps what was found)...",
              file=sys.stderr)

    total = read = skipped = 0
    stopped = False
    try:
        if args.all_programs:
            for pid, name in targets:
                try:
                    memory = open_process(pid)
                    try:
                        print(f"\n===== {name} (PID {pid}) =====", file=out)
                        for line in results(memory, args):
                            print(line, file=out)
                            total += 1
                    finally:
                        memory.close()
                    read += 1
                except (PermissionError, ProcessLookupError, FileNotFoundError):
                    skipped += 1            # protected, or it closed meanwhile
        else:
            try:
                for line in results(memory, args):
                    print(line, file=out)
                    total += 1
            finally:
                memory.close()
    except KeyboardInterrupt:
        stopped = True
    finally:
        if path:
            out.close()

    print(f"{'Stopped early. ' if stopped else ''}{total} texts found.", file=sys.stderr)
    if args.all_programs:
        print(f"{read} programs read, {skipped} skipped (no access, or closed).",
              file=sys.stderr)
    if path:
        size = os.path.getsize(path) / 1e6
        print(f"Saved to {path} ({size:.1f} MB)", file=sys.stderr)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        sys.exit("\nStopped.")
    except BrokenPipeError:
        os.dup2(os.open(os.devnull, os.O_WRONLY), 1)
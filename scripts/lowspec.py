#!/usr/bin/env python3
"""Boot MENACE under the limits of a weaker PC and measure how long it takes.

    scripts/lowspec.py profiles                 # what each profile limits
    scripts/lowspec.py run laptop8              # one limited boot to the title screen
    scripts/lowspec.py run none --repeat 3      # this PC unlimited, for comparison
    scripts/lowspec.py run sata16 --label before # name a run for the table
    scripts/lowspec.py run none --film 2        # skip the intro film after 2 s (dev build)
    scripts/lowspec.py run none --until splash  # stop at the splash
    scripts/lowspec.py run laptop8 --hold       # stay up after the title, Ctrl-C ends it
    scripts/lowspec.py runs                     # every recorded run side by side

Setup, once: set the game's Steam launch options to the line `run` prints when it
is missing. With no run waiting, that line starts the game as normal in a window.

A run is headless (gamescope, no window, no sound) and still uses the real GPU. The
limits go on the game's own systemd scope, so nothing else on the PC is slowed.
The disk limit needs the io controller, which `profiles` explains when it is missing.

The table's `splash` is what a player waits for with nothing on screen. `bar` is the loading
bar between the intro film and the title, where the game and the mods load their templates.
Some of that loads while the film plays, so compare runs with the same --film. `read` (GB
from disk) and `main` (the main thread's CPU seconds), both up to the last screen the run
reached, are what a slower disk and a slower core would stretch.

What a run cannot show: a slower CPU core, a slow GPU, an integrated GPU's textures taking up RAM,
Windows' own memory accounting, and antivirus scans. The VRAM figure is only what
the game is told it has.
"""

import argparse
import dataclasses
import datetime
import glob
import json
import os
import re
import shutil
import signal
import statistics
import subprocess
import sys
import time

APP_ID = "2432860"
STATE = os.path.expanduser("~/.local/state/womenace-lowspec")
REQUEST = os.path.join(STATE, "request.json")
STARTED = os.path.join(STATE, "started.json")
RESULTS = os.path.join(STATE, "runs.jsonl")
REQUEST_LIFETIME = 90
OVERRIDES = "version=n,b;winhttp=n,b"
UNIT_PREFIX = "womenace-lowspec-"
SINK = "womenace_lowspec"
GIB = 1024**3


@dataclasses.dataclass(frozen=True)
class Profile:
    about: str
    ram_gb: float | None = None  # what the game may use, after Windows has taken its share
    swap_gb: float | None = None
    cores: int | None = None  # physical cores, each with its SMT sibling
    vram_mb: int | None = None
    disk_mbps: int | None = None


# Every profile has an SSD, because the game recommends one.
PROFILES = {
    "none": Profile("this PC, unlimited"),
    "laptop8": Profile("8 GB laptop, SATA SSD", 5, 4, 2, 2048, 500),
    "sata16": Profile("16 GB desktop, SATA SSD", 12, 4, 4, 4096, 500),
}

# Log markers in boot order. The film plays from splash to film_end, for a fixed time unless
# --film cuts it short.
MARKERS = [
    ("bundles", re.compile(r"Memory after bundle load")),
    ("templates", re.compile(r"Memory after first early template registration")),
    ("splash", re.compile(r"\[ui\] (?:Activate|OpenScreen) 'SplashUIScreen")),
    ("film_end", re.compile(r"\] Scene loaded: Title ")),
    ("title", re.compile(r"\[ui\] (?:Activate|OpenScreen) 'TitleUIScreen")),
]
STAMP = re.compile(r"^\[(\d\d):(\d\d):(\d\d)\.(\d{3})\]")


def die(message):
    sys.exit(f"lowspec: {message}")


def read(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as handle:
            return handle.read()
    except OSError:
        return ""


def write_json(path, value):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    temporary = path + ".tmp"
    with open(temporary, "w", encoding="utf-8") as handle:
        json.dump(value, handle)
    os.replace(temporary, path)


def game_dir():
    candidates = [
        os.environ.get("MENACE_DIR"),
        "~/.steam/steam/steamapps/common/Menace",
        "~/.local/share/Steam/steamapps/common/Menace",
        "~/Steam/steamapps/common/Menace",
    ]
    for path in filter(None, candidates):
        path = os.path.realpath(os.path.expanduser(path))
        if os.path.isdir(path):
            return path
    die("cannot find the game. Set MENACE_DIR to its folder.")


# ---- the launch wrapper, run by Steam ----


def core_list(count):
    """The first `count` physical cores as logical CPU numbers, siblings together."""
    groups = []
    paths = glob.glob("/sys/devices/system/cpu/cpu[0-9]*/topology/thread_siblings_list")
    for path in sorted(paths, key=lambda p: int(re.search(r"cpu(\d+)/", p).group(1))):
        cpus = []
        for part in read(path).strip().split(","):
            first, _, last = part.partition("-")
            cpus.extend(range(int(first), int(last or first) + 1))
        if cpus not in groups:
            groups.append(cpus)
    return [cpu for group in groups[:count] for cpu in group]


def limited_command(request, command):
    """The headless, limited form of the game's command line."""
    profile = Profile(**request["profile"])
    # Steam's library paths are for the game. systemd-run and taskset are the system's
    # own, so the paths are taken off for them and handed back to the game by env.
    library_paths = [f"{k}={v}" for k, v in os.environ.items() if k.startswith("LD_")]
    # Steam's launch wrapper otherwise moves the game into a scope of its own, out of
    # reach of the limits.
    settings = [f"WINEDLLOVERRIDES={OVERRIDES}", f"PULSE_SINK={SINK}",
                "STEAM_LAUNCH_WRAPPER_SCOPE=0"]
    if profile.vram_mb:
        settings.append(f"DXVK_CONFIG=dxgi.maxDeviceMemory = {profile.vram_mb}")

    scope = ["systemd-run", "--user", "--scope", "--quiet", f"--unit={request['unit']}"]
    properties = ["MemoryAccounting=yes"]
    if profile.ram_gb:
        properties.append(f"MemoryMax={int(profile.ram_gb * GIB)}")
    if profile.swap_gb is not None:
        properties.append(f"MemorySwapMax={int(profile.swap_gb * GIB)}")
    if request["disk_limited"]:
        properties.append(f"IOReadBandwidthMax={request['game']} {profile.disk_mbps}M")
    for value in properties:
        scope += ["-p", value]

    pinned = []
    if profile.cores:
        cpus = core_list(profile.cores)
        joined = ",".join(map(str, cpus))
        # The affinity holds the threads. The topology makes the game see that many
        # cores, so it sizes its worker pools as it would on the weaker PC.
        settings.append(f"WINE_CPU_TOPOLOGY={len(cpus)}:{joined}")
        pinned = ["taskset", "-c", joined]

    clean = ["env"] + [arg for k in os.environ if k.startswith("LD_") for arg in ("-u", k)]
    # gamescope sits outside the scope, so its own work does not count against the game.
    return (
        ["gamescope", "--backend", "headless", "-W", "1600", "-H", "900", "--"]
        + clean + scope + ["--"] + pinned + ["env"] + library_paths + settings + command
    )


def take_request():
    """The waiting run, if there is one. Taking it removes it, so it applies once."""
    try:
        request = json.loads(read(REQUEST))
        os.remove(REQUEST)
    except (OSError, ValueError):
        return None
    return request if 0 <= time.time() - request["created"] <= REQUEST_LIFETIME else None


def wrap(command):
    if not command:
        die("wrap is for Steam's launch options and needs a command")
    # A broken request must never stop the game from starting normally.
    try:
        request = take_request()
        limited = limited_command(request, command) if request else None
        if limited:
            write_json(STARTED, {"unit": request["unit"], "at": time.time()})
    except Exception as error:  # noqa: BLE001
        print(f"lowspec: starting without limits: {error}", file=sys.stderr)
        limited = None
    if limited:
        os.execvp(limited[0], limited)
    os.environ["WINEDLLOVERRIDES"] = OVERRIDES
    os.execvp(command[0], command)


# ---- a run ----


def processes():
    for entry in os.listdir("/proc"):
        if entry.isdigit():
            name = read(f"/proc/{entry}/comm").strip()
            args = read(f"/proc/{entry}/cmdline").replace("\0", " ")
            yield int(entry), name, args


def game_processes():
    """Anything that means a game, or a session left over from one, is up."""
    return [
        (pid, name) for pid, name, args in processes()
        if name == "Menace.exe"
        or (name.startswith("gamescope") and "steam-launch-wrapper" in args and APP_ID in args)
    ]


def preflight(game):
    for tool in ("gamescope", "systemd-run", "taskset", "steam", "pactl"):
        if not shutil.which(tool):
            die(f"{tool} is not installed")
    running = game_processes()
    if running:
        die(f"the game is already up, leaving it alone: {running}")
    if not any(name == "steam" for _, name, _ in processes()):
        die("Steam is not running")
    me = os.path.realpath(__file__)
    option = f"{me} wrap %command%"
    configs = glob.glob(os.path.expanduser("~/.steam/steam/userdata/*/config/localconfig.vdf"))
    # Without the wrapper Steam would open an unlimited window over whatever is on screen.
    if not any(option in read(path) for path in configs):
        die(f"set the game's Steam launch options to this line, then run again:\n\n    {option}\n")
    flags = read(os.path.join(game, "UserData", "jiangyu-flags")).split("\n")
    if "debug" not in [line.strip() for line in flags]:
        die("UserData/jiangyu-flags needs `debug`, which logs the screens a run times")


def disk_limits_work():
    uid = os.getuid()
    path = f"/sys/fs/cgroup/user.slice/user-{uid}.slice/user@{uid}.service/cgroup.controllers"
    return "io" in read(path).split()


DISK_HELP = """This user may not limit disk speed, so the disk runs at FULL SPEED.
To allow it, once, then log out and in:

    sudo mkdir -p /etc/systemd/system/user@.service.d
    printf '[Service]\\nDelegate=cpu cpuset io memory pids\\n' | \\
        sudo tee /etc/systemd/system/user@.service.d/delegate.conf
    sudo systemctl daemon-reload
"""


def evict(folder):
    """Drop a folder's files from the page cache, so they are read from disk again."""
    for root, _, names in os.walk(folder):
        for name in names:
            try:
                handle = os.open(os.path.join(root, name), os.O_RDONLY | os.O_NONBLOCK)
            except OSError:
                continue
            try:
                os.posix_fadvise(handle, 0, 0, os.POSIX_FADV_DONTNEED)
            except OSError:
                pass
            finally:
                os.close(handle)


def unit_property(unit, name):
    result = subprocess.run(
        ["systemctl", "--user", "show", unit, "-p", name, "--value"],
        capture_output=True, text=True, check=False)
    return result.stdout.strip()


def sample(cgroup, seen):
    """Update the highest figures seen. The kernel's files go with the scope."""
    for key, name in (("ram_peak", "memory.peak"), ("swap_peak", "memory.swap.peak")):
        text = read(f"{cgroup}/{name}").strip()
        if text.isdigit():
            seen[key] = max(seen.get(key, 0), int(text))
    # The peak above counts cached files, which fill any limit. This is what the game holds.
    stat = dict(line.split() for line in read(f"{cgroup}/memory.stat").splitlines())
    held = int(stat.get("anon", 0)) + int(stat.get("shmem", 0))
    seen["held_peak"] = max(seen.get("held_peak", 0), held)
    for line in read(f"{cgroup}/memory.events").splitlines():
        name, _, value = line.partition(" ")
        if name == "oom_kill":
            seen["oom_kills"] = int(value)
    stalled = re.search(r"^some .*total=(\d+)", read(f"{cgroup}/memory.pressure"), re.M)
    if stalled:
        seen["memory_stall"] = int(stalled.group(1)) / 1e6


def work_done(cgroup):
    """What the game has read from disk and how long its main thread has computed.

    Both hold on any PC, so they show what a slower disk or CPU would cost.
    """
    for pid in scope_members(cgroup):
        if read(f"/proc/{pid}/comm").strip() != "Menace.exe":
            continue
        disk = re.search(r"^read_bytes: (\d+)", read(f"/proc/{pid}/io"), re.M)
        fields = read(f"/proc/{pid}/task/{pid}/stat").rpartition(")")[2].split()
        if disk and len(fields) > 12:
            ticks = int(fields[11]) + int(fields[12])
            return {"disk_read": int(disk.group(1)),
                    "main_cpu": ticks / os.sysconf("SC_CLK_TCK")}
    return {}


def parse_log(text, started):
    """Seconds from the launch to each marker, and the loader's own slow steps."""
    day = datetime.datetime.fromtimestamp(started)
    marks, slow, memory, last = {}, [], [], None
    for line in text.splitlines():
        stamp = STAMP.match(line)
        if not stamp:
            continue
        hour, minute, second, milli = map(int, stamp.groups())
        at = day.replace(hour=hour, minute=minute, second=second, microsecond=milli * 1000)
        seconds = at.timestamp() - started
        if seconds < -43200:  # past midnight
            seconds += 86400
        marks.setdefault("first_log", seconds)
        for name, pattern in MARKERS:
            if name not in marks and pattern.search(line):
                marks[name] = seconds
        if "Startup slow operation:" in line:
            slow.append(line.split("Startup slow operation:")[1].strip())
        if "] Memory after" in line:
            memory.append(line.split("] ", 2)[-1])
        last = line
    return marks, slow, memory, last


def scope_folder(unit):
    group = unit_property(unit, "ControlGroup")
    return "/sys/fs/cgroup" + group if group else None


def scope_members(cgroup):
    return [int(p) for p in read(f"{cgroup}/cgroup.procs").split()] if cgroup else []


def end_session(unit):
    """Close what this run started, and only that."""
    cgroup = scope_folder(unit)

    def members():
        return scope_members(cgroup)

    # The game first, so that Wine can save the prefix's registry and leave by itself.
    for pid in members():
        if read(f"/proc/{pid}/comm").strip() == "Menace.exe":
            signal_process(pid, signal.SIGKILL)
    deadline = time.time() + 15
    while members() and time.time() < deadline:
        time.sleep(0.5)
    if members():
        subprocess.run(["systemctl", "--user", "kill", "-s", "KILL", unit],
                       capture_output=True, check=False)
        time.sleep(1)
    subprocess.run(["systemctl", "--user", "reset-failed", unit], capture_output=True, check=False)
    # The unit's name is on gamescope's command line, which tells it from anyone else's.
    for sig in (signal.SIGTERM, signal.SIGKILL):
        left = [pid for pid, name, args in processes()
                if name.startswith("gamescope") and f"--unit={unit}" in args]
        if not left:
            break
        for pid in left:
            signal_process(pid, sig)
        time.sleep(3)


def skip_film():
    """Leave the intro film through the dev build's bridge, and return whether it did.

    Asked again until the film is gone. The bridge exits with 0 for a verb that failed too, so
    the answer is read from its text.
    """
    bridge = os.path.join(os.path.dirname(os.path.abspath(__file__)), "bridge.py")
    try:
        answer = subprocess.run([sys.executable, bridge, "verb", "Boot.Skip", "--mutate"],
                                capture_output=True, text=True, timeout=10, check=False).stdout
        return "ok = True" in answer
    except subprocess.TimeoutExpired:
        return False


def signal_process(pid, sig):
    try:
        os.kill(pid, sig)
    except ProcessLookupError:
        pass


def run_once(name, profile, args, game):
    preflight(game)
    log = os.path.join(game, "MelonLoader", "Latest.log")
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    unit = f"{UNIT_PREFIX}{stamp}.scope"
    disk_limited = bool(profile.disk_mbps) and disk_limits_work()
    if profile.disk_mbps and not disk_limited:
        print("disk at full speed, see `lowspec.py profiles`", file=sys.stderr)
    if not args.warm:
        evict(game)

    sink = subprocess.run(
        ["pactl", "load-module", "module-null-sink", f"sink_name={SINK}"],
        capture_output=True, text=True, timeout=10, check=False).stdout.strip()
    seen, outcome, started = {}, None, None
    film_skipped = args.film is None
    marks, slow, memory, last, text = {}, [], [], None, ""
    try:
        if os.path.exists(STARTED):
            os.remove(STARTED)
        write_json(REQUEST, {
            "created": time.time(), "unit": unit, "game": game,
            "profile": dataclasses.asdict(profile), "disk_limited": disk_limited,
        })
        subprocess.Popen(["steam", "-applaunch", APP_ID], start_new_session=True,
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        deadline = time.time() + REQUEST_LIFETIME
        while time.time() < deadline and not os.path.exists(STARTED):
            time.sleep(0.5)
        if not os.path.exists(STARTED):
            die("Steam never started the game through the wrapper")
        started = json.loads(read(STARTED))["at"]
        print(f"{name}: started, {unit}", flush=True)

        cgroup, reached_at, reported, contained = None, None, set(), False
        while outcome is None:
            time.sleep(1)
            if not cgroup:
                cgroup = scope_folder(unit)
            if cgroup:
                sample(cgroup, seen)
            if os.path.exists(log) and os.path.getmtime(log) >= started:
                text = read(log)
                marks, slow, memory, last = parse_log(text, started)
                for key in marks.keys() - reported:
                    reported.add(key)
                    if key in ("splash", "title"):
                        seen.update(work_done(cgroup))
                    print(f"  {marks[key]:7.1f} s  {key}", flush=True)
            if args.film is not None and "splash" in marks and "film_end" not in marks:
                if time.time() - started - marks["splash"] >= args.film:
                    film_skipped = skip_film() or film_skipped
            if args.until in marks and reached_at is None:
                reached_at = time.time()
                if args.hold:
                    print("  holding, Ctrl-C to end")
            if "first_log" in marks and not contained:
                # A game outside the scope runs without limits, so its times mean nothing.
                contained = any(read(f"/proc/{pid}/comm").strip() == "Menace.exe"
                                for pid in scope_members(cgroup))
                if not contained and game_processes():
                    outcome = "escaped the limits"
                    break
            if cgroup and not os.path.isdir(cgroup):
                killed = seen.get("oom_kills") or unit_property(unit, "Result") == "oom-kill"
                outcome = "out of memory" if killed else "game exited"
            elif reached_at and not args.hold and time.time() - reached_at >= args.settle:
                outcome = "ok"
            elif not reached_at and time.time() - started > args.timeout:
                outcome = "timed out"
    except KeyboardInterrupt:
        outcome = "ok" if args.until in marks else "interrupted"
    finally:
        if os.path.exists(REQUEST):
            os.remove(REQUEST)
        end_session(unit)
        if sink.isdigit():
            subprocess.run(["pactl", "unload-module", sink], capture_output=True, check=False)

    # Loading goes on behind the film, so a film played in full is another test.
    if outcome == "ok" and not film_skipped:
        outcome = "film not skipped"

    result = {
        "run": stamp, "profile": name, "label": args.label, "outcome": outcome,
        "cold": not args.warm, "disk_limited": disk_limited, "marks": marks,
        "slow": slow, "memory": memory, "last_line": last,
        "max_khz": read("/sys/devices/system/cpu/cpu0/cpufreq/scaling_max_freq").strip(), **seen,
    }
    os.makedirs(STATE, exist_ok=True)
    with open(RESULTS, "a", encoding="utf-8") as handle:
        handle.write(json.dumps(result) + "\n")
    with open(os.path.join(STATE, f"{stamp}.log"), "w", encoding="utf-8") as handle:
        handle.write(text)
    if outcome != "ok":
        print(f"  {outcome}. Last log line: {last}")
    return result


def run(args):
    game, profile = game_dir(), PROFILES[args.profile]
    results = []
    for _ in range(args.repeat):
        results.append(run_once(args.profile, profile, args, game))
        if results[-1]["outcome"] == "interrupted":
            break
    print()
    table(results)
    splashes = [r["marks"]["splash"] for r in results if "splash" in r["marks"]]
    if len(splashes) > 1:
        print(f"\nmedian to splash: {statistics.median(splashes):.1f} s")
    print(f"\nlogs and results: {STATE}")
    if any(r["outcome"] != "ok" for r in results):
        sys.exit(1)


def table(results):
    print(f"{'run':16}{'profile':9}{'label':14}{'cache':6}{'disk':6}{'bundles':>8}{'splash':>8}"
          f"{'bar':>7}{'title':>8}{'read':>7}{'main':>7}{'held':>7}{'swap':>7}{'stall':>7}  outcome")
    for r in results:
        marks = [f"{r['marks'][k]:.1f}" if k in r["marks"] else "-"
                 for k in ("bundles", "splash", "title")]
        bar = "-"
        if "film_end" in r["marks"] and "title" in r["marks"]:
            bar = f"{r['marks']['title'] - r['marks']['film_end']:.1f}"
        print(f"{r['run']:16}{r['profile']:9}{(r['label'] or '-')[:13]:14}"
              f"{'cold' if r['cold'] else 'warm':6}{'slow' if r['disk_limited'] else 'full':6}"
              f"{marks[0]:>8}{marks[1]:>8}{bar:>7}{marks[2]:>8}"
              f"{r.get('disk_read', 0) / 1e9:>6.1f}G{r.get('main_cpu', 0):>6.1f}s"
              f"{r.get('held_peak', 0) / GIB:>6.1f}G{r.get('swap_peak', 0) / GIB:>6.1f}G"
              f"{r.get('memory_stall', 0):>6.1f}s  {r['outcome']}")


def main():
    # Steam's command line is passed through whole, so argparse never sees it.
    if sys.argv[1:2] == ["wrap"]:
        wrap(sys.argv[2:])
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("profiles", help="list the profiles")
    commands.add_parser("runs", help="list the recorded runs")
    start = commands.add_parser("run", help="boot the game under a profile and time it")
    start.add_argument("profile", choices=PROFILES)
    start.add_argument("--repeat", type=int, default=1)
    start.add_argument("--label", help="a name for the table, such as before or after")
    start.add_argument("--warm", action="store_true", help="keep the game's files cached")
    start.add_argument("--hold", action="store_true", help="stay up after the last screen")
    start.add_argument("--film", type=float, metavar="SECONDS",
                       help="skip the intro film after this long, which needs a dev build")
    start.add_argument("--until", choices=("splash", "title"), default="title",
                       help="the last screen to time")
    start.add_argument("--settle", type=float, default=10, help="seconds to stay at that screen")
    start.add_argument("--timeout", type=float, default=900, help="seconds to reach that screen")
    args = parser.parse_args()

    if args.command == "run":
        run(args)
    elif args.command == "runs":
        table([json.loads(line) for line in read(RESULTS).splitlines()])
    else:
        for name, profile in PROFILES.items():
            limits = {k: v for k, v in dataclasses.asdict(profile).items() if v and k != "about"}
            print(f"{name:9}{profile.about:28}{', '.join(f'{k} {v}' for k, v in limits.items())}")
        if not disk_limits_work():
            print(f"\n{DISK_HELP}")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""
Aggregate SoundResearchVRGame sessions into analysis tables.

Input : a folder with session directories (<participant>_<timestamp>/ containing
        meta.json, events.csv, trajectory.csv, optional summary.json and layout.csv),
        optionally plan.csv from New-StudyPlan.ps1 and the PRE/POST questionnaire
        exports from Google Forms (CSV).
Output: sessions.csv      one row per session (telemetry metrics)
        participants.csv  one row per participant: last completed session + plan
                          condition + questionnaire scores
        plots/<session>.png (with --plots, needs matplotlib)

Standard library only; matplotlib is optional.

    python Tools/analyze_sessions.py --sessions sessions --plan plan/plan.csv \
        --pre pre.csv --post post.csv --out analysis --plots
"""
from __future__ import annotations

import argparse
import csv
import heapq
import json
import math
import os
import sys
from collections import defaultdict

# ----------------------------------------------------------------------------- io

def read_csv(path):
    with open(path, encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def fnum(v, default=float("nan")):
    try:
        return float(v)
    except (TypeError, ValueError):
        return default


def write_csv(path, rows, columns):
    with open(path, "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=columns, extrasaction="ignore")
        w.writeheader()
        for r in rows:
            w.writerow({k: fmt(r.get(k)) for k in columns})


def fmt(v):
    if v is None:
        return ""
    if isinstance(v, float):
        if math.isnan(v):
            return ""
        return f"{v:.4g}" if abs(v) < 1e-3 else f"{v:.4f}".rstrip("0").rstrip(".")
    return v

# ----------------------------------------------------------------------- geometry

class Layout:
    """Obstacle footprints from layout.csv plus a rasteriser for path planning."""

    def __init__(self, rows):
        self.rows = rows
        self.start = None
        self.finish_maze = []
        self.finish_training = []
        self.obstacles = []  # (group, shape, x, z, yaw, sx, sz, r)
        for r in rows:
            g, shape = r["group"], r["shape"]
            x, z = fnum(r["x"]), fnum(r["z"])
            if g == "start":
                self.start = (x, z)
            elif g == "finish_maze":
                self.finish_maze.append(r)
            elif g == "finish_training":
                self.finish_training.append(r)
            else:
                self.obstacles.append((g, shape, x, z, fnum(r["yaw_deg"], 0.0),
                                       fnum(r["size_x"], 0.0), fnum(r["size_z"], 0.0), fnum(r["radius"], 0.0)))

    @staticmethod
    def _center(rows):
        if not rows:
            return None
        xs = [fnum(r["x"]) for r in rows]
        zs = [fnum(r["z"]) for r in rows]
        return (sum(xs) / len(xs), sum(zs) / len(zs))

    def finish_center(self, stage):
        return self._center(self.finish_maze if stage == "maze" else self.finish_training)

    def footprints(self, groups):
        return [o for o in self.obstacles if o[0] in groups]

    def bounds(self, groups, margin=1.0):
        xs, zs = [], []
        for _, shape, x, z, _, sx, sz, r in self.footprints(groups):
            e = max(sx, sz) / 2 if shape == "box" else r
            xs += [x - e, x + e]
            zs += [z - e, z + e]
        if not xs:
            return None
        return (min(xs) - margin, min(zs) - margin, max(xs) + margin, max(zs) + margin)

    def rasterise(self, groups, cell, inflate):
        """Occupancy grid (list of bytearrays) covering the bounds of the given groups."""
        b = self.bounds(groups, margin=inflate + 1.0)
        if not b:
            return None
        x0, z0, x1, z1 = b
        nx, nz = int(math.ceil((x1 - x0) / cell)), int(math.ceil((z1 - z0) / cell))
        grid = [bytearray(nx) for _ in range(nz)]
        for _, shape, x, z, yaw, sx, sz, r in self.footprints(groups):
            if shape == "box":
                hx, hz = sx / 2 + inflate, sz / 2 + inflate
                c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
                reach = math.hypot(hx, hz)
                i0, i1 = max(0, int((x - reach - x0) / cell)), min(nx - 1, int((x + reach - x0) / cell))
                j0, j1 = max(0, int((z - reach - z0) / cell)), min(nz - 1, int((z + reach - z0) / cell))
                for j in range(j0, j1 + 1):
                    wz = z0 + (j + 0.5) * cell - z
                    row = grid[j]
                    for i in range(i0, i1 + 1):
                        wx = x0 + (i + 0.5) * cell - x
                        # world -> box local (Unity yaw rotates x towards z for positive angles)
                        lx = wx * c - wz * s
                        lz = wx * s + wz * c
                        if abs(lx) <= hx and abs(lz) <= hz:
                            row[i] = 1
            else:
                rr = r + inflate
                i0, i1 = max(0, int((x - rr - x0) / cell)), min(nx - 1, int((x + rr - x0) / cell))
                j0, j1 = max(0, int((z - rr - z0) / cell)), min(nz - 1, int((z + rr - z0) / cell))
                for j in range(j0, j1 + 1):
                    wz = z0 + (j + 0.5) * cell - z
                    row = grid[j]
                    for i in range(i0, i1 + 1):
                        wx = x0 + (i + 0.5) * cell - x
                        if wx * wx + wz * wz <= rr * rr:
                            row[i] = 1
        return grid, (x0, z0, cell, nx, nz)


def astar(grid, meta, start, goal):
    """8-connected A* on the occupancy grid; returns (length_m, path_points) or (nan, [])."""
    x0, z0, cell, nx, nz = meta

    def to_cell(p):
        i = min(nx - 1, max(0, int((p[0] - x0) / cell)))
        j = min(nz - 1, max(0, int((p[1] - z0) / cell)))
        return i, j

    def free_near(c):
        # nudge start/goal out of an occupied cell (participant may start touching a wall)
        for rad in range(0, 8):
            for dj in range(-rad, rad + 1):
                for di in range(-rad, rad + 1):
                    i, j = c[0] + di, c[1] + dj
                    if 0 <= i < nx and 0 <= j < nz and not grid[j][i]:
                        return i, j
        return None

    s, g = free_near(to_cell(start)), free_near(to_cell(goal))
    if s is None or g is None:
        return float("nan"), []

    def h(c):
        dx, dz = abs(c[0] - g[0]), abs(c[1] - g[1])
        return (dx + dz) + (math.sqrt(2) - 2) * min(dx, dz)

    openq = [(h(s), 0.0, s)]
    best = {s: 0.0}
    came = {}
    moves = [(1, 0, 1.0), (-1, 0, 1.0), (0, 1, 1.0), (0, -1, 1.0),
             (1, 1, math.sqrt(2)), (1, -1, math.sqrt(2)), (-1, 1, math.sqrt(2)), (-1, -1, math.sqrt(2))]
    while openq:
        _, gcost, c = heapq.heappop(openq)
        if c == g:
            path = [c]
            while path[-1] in came:
                path.append(came[path[-1]])
            path.reverse()
            pts = [(x0 + (i + 0.5) * cell, z0 + (j + 0.5) * cell) for i, j in path]
            return gcost * cell, pts
        if gcost > best.get(c, float("inf")):
            continue
        for di, dj, w in moves:
            i, j = c[0] + di, c[1] + dj
            if not (0 <= i < nx and 0 <= j < nz) or grid[j][i]:
                continue
            if di and dj and (grid[c[1]][i] or grid[j][c[0]]):
                continue  # no corner cutting
            n = (i, j)
            ng = gcost + w
            if ng < best.get(n, float("inf")):
                best[n] = ng
                came[n] = c
                heapq.heappush(openq, (ng + h(n), ng, n))
    return float("nan"), []

# ------------------------------------------------------------------------ session

def wrap_delta(a, b):
    d = (b - a + 180.0) % 360.0 - 180.0
    return d


def analyse_session(path, cell, inflate, want_plot):
    meta = read_json(os.path.join(path, "meta.json")) if os.path.exists(os.path.join(path, "meta.json")) else {}
    summary = read_json(os.path.join(path, "summary.json")) if os.path.exists(os.path.join(path, "summary.json")) else {}
    events = read_csv(os.path.join(path, "events.csv")) if os.path.exists(os.path.join(path, "events.csv")) else []
    traj = read_csv(os.path.join(path, "trajectory.csv")) if os.path.exists(os.path.join(path, "trajectory.csv")) else []
    layout = Layout(read_csv(os.path.join(path, "layout.csv"))) if os.path.exists(os.path.join(path, "layout.csv")) else None

    row = {
        "session": os.path.basename(path),
        "participantId": meta.get("participantId", ""),
        "condition": meta.get("condition", ""),
        "sonification": meta.get("sonification", ""),
        "spatialize": meta.get("spatialize", ""),
        "spatializerActive": meta.get("spatializerActive", ""),
        "spatializerPlugin": meta.get("spatializerPlugin", ""),
        "noiseColor": meta.get("noiseColor", ""),
        "mazeMirror": meta.get("mazeMirror", ""),
        "trainingHaptics": meta.get("trainingHaptics", ""),
        "mazeHaptics": meta.get("mazeHaptics", ""),
        "headPushback": meta.get("headPushback", ""),
        "startedLocal": meta.get("startedLocal", ""),
        "deviceModel": meta.get("deviceModel", ""),
        "appVersion": meta.get("appVersion", ""),
        "completed": summary.get("completed", False),
        "sessionSeconds": fnum(summary.get("sessionSeconds")),
        "trainingSeconds": fnum(summary.get("trainingSeconds")),
        "mazeTimeSeconds": fnum(summary.get("mazeTimeSeconds")),
        "mazeDistanceMeters": fnum(summary.get("mazeDistanceMeters")),
        "listenerVolume": fnum(summary.get("listenerVolume")),
        "notes": meta.get("notes", ""),
    }

    # --- events per stage
    def count(stage, ev, detail=None):
        return sum(1 for e in events if e["stage"] == stage and e["event"] == ev and (detail is None or e["detail"] == detail))

    for stage in ("training", "maze"):
        row[f"{stage}_zoneEnters"] = count(stage, "zone_enter")
        row[f"{stage}_zoneEntersLeft"] = count(stage, "zone_enter", "left")
        row[f"{stage}_zoneEntersRight"] = count(stage, "zone_enter", "right")
        row[f"{stage}_zoneEntersCenter"] = count(stage, "zone_enter", "center")
        row[f"{stage}_contacts"] = count(stage, "contact")
    row["confirmIgnored"] = sum(1 for e in events if e["event"] == "confirm_ignored")
    row["volumeChanges"] = sum(1 for e in events if e["event"] == "volume_change")
    for e in events:
        if e["event"] == "calibration_end":
            row["calibratedVolume"] = fnum(e["value"])

    # stage durations from stage_change events (works for aborted sessions too)
    stage_t = {}
    for e in events:
        if e["event"] == "stage_change":
            stage_t[e["subject"]] = fnum(e["t_s"])
    if "maze" in stage_t and "training" in stage_t and math.isnan(row["trainingSeconds"]):
        row["trainingSeconds"] = stage_t["maze"] - stage_t["training"]
    if "maze" in stage_t and math.isnan(row["mazeTimeSeconds"]):
        end = stage_t.get("finished")
        if end is None and events:
            end = fnum(events[-1]["t_s"])
        if end is not None:
            row["mazeTimeSeconds"] = end - stage_t["maze"]

    # --- trajectory metrics (maze stage)
    maze = [t for t in traj if t["stage"] == "maze"]
    if len(maze) >= 2:
        dist = 0.0
        moving_time = 0.0
        total_time = 0.0
        yaw_abs = 0.0
        inside_time = 0.0
        near_time = 0.0
        nearest = []
        for a, b in zip(maze, maze[1:]):
            dt = fnum(b["t_s"]) - fnum(a["t_s"])
            if dt <= 0:
                continue
            d = math.hypot(fnum(b["head_x"]) - fnum(a["head_x"]), fnum(b["head_z"]) - fnum(a["head_z"]))
            dist += d
            total_time += dt
            if d / dt >= 0.1:
                moving_time += dt
            yaw_abs += abs(wrap_delta(fnum(a["head_yaw_deg"]), fnum(b["head_yaw_deg"])))
            if fnum(a.get("sources_inside"), 0) > 0:
                inside_time += dt
            nd = fnum(a.get("nearest_dist_m"))
            if not math.isnan(nd):
                nearest.append(nd)
                if nd <= 2.5:
                    near_time += dt
        row["traj_mazeDistance"] = dist
        row["traj_mazeSeconds"] = total_time
        row["meanSpeed"] = dist / total_time if total_time else float("nan")
        row["movingFraction"] = moving_time / total_time if total_time else float("nan")
        row["headYawDegPerSec"] = yaw_abs / total_time if total_time else float("nan")
        row["insideZoneFraction"] = inside_time / total_time if total_time else float("nan")
        row["audibleFraction"] = near_time / total_time if total_time else float("nan")
        row["nearestDistMean"] = sum(nearest) / len(nearest) if nearest else float("nan")
        row["nearestDistMin"] = min(nearest) if nearest else float("nan")
        row["zoneEntersPer10m"] = 10.0 * row["maze_zoneEnters"] / dist if dist else float("nan")

        # --- shortest path and route efficiency
        if layout and layout.finish_center("maze"):
            start = (fnum(maze[0]["head_x"]), fnum(maze[0]["head_z"]))
            goal = layout.finish_center("maze")
            ras = layout.rasterise({"maze", "static"}, cell, inflate)
            if ras:
                grid, gmeta = ras
                length, spath = astar(grid, gmeta, start, goal)
                row["shortestPathMeters"] = length
                row["routeEfficiency"] = length / dist if dist and not math.isnan(length) else float("nan")
                row["straightLineMeters"] = math.hypot(goal[0] - start[0], goal[1] - start[1])
                if want_plot:
                    plot_session(path, layout, maze, events, spath)
    return row

# ---------------------------------------------------------------------------- plot

def plot_session(path, layout, maze, events, spath):
    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        from matplotlib.patches import Rectangle, Circle
        import matplotlib.transforms as mtransforms
    except ImportError:
        print("matplotlib not installed, skipping plots", file=sys.stderr)
        return
    fig, ax = plt.subplots(figsize=(10, 10))
    for g, shape, x, z, yaw, sx, sz, r in layout.footprints({"maze", "static"}):
        color = "0.3" if g == "static" else "tab:gray"
        if shape == "box":
            rect = Rectangle((x - sx / 2, z - sz / 2), sx, sz, color=color, alpha=0.6)
            # Unity yaw is clockwise seen from above; matplotlib rotates counter-clockwise
            rect.set_transform(mtransforms.Affine2D().rotate_deg_around(x, z, -yaw) + ax.transData)
            ax.add_patch(rect)
        else:
            ax.add_patch(Circle((x, z), r, color=color, alpha=0.6))
    for rrow in layout.finish_maze:
        ax.add_patch(Rectangle((fnum(rrow["x"]) - fnum(rrow["size_x"]) / 2, fnum(rrow["z"]) - fnum(rrow["size_z"]) / 2),
                               fnum(rrow["size_x"]), fnum(rrow["size_z"]), color="tab:green", alpha=0.5))
    xs = [fnum(t["head_x"]) for t in maze]
    zs = [fnum(t["head_z"]) for t in maze]
    ax.plot(xs, zs, "-", color="tab:blue", lw=1.2, label="trajektoria (głowa)")
    if spath:
        ax.plot([p[0] for p in spath], [p[1] for p in spath], "--", color="tab:orange", lw=1.2, label="najkrótsza ścieżka")
    ze = [(fnum(e["x"]), fnum(e["z"])) for e in events if e["stage"] == "maze" and e["event"] == "zone_enter"]
    if ze:
        ax.plot([p[0] for p in ze], [p[1] for p in ze], "o", color="tab:red", ms=4, label="zone_enter")
    ct = [(fnum(e["x"]), fnum(e["z"])) for e in events if e["stage"] == "maze" and e["event"] == "contact"]
    if ct:
        ax.plot([p[0] for p in ct], [p[1] for p in ct], "x", color="k", ms=6, label="contact")
    ax.set_aspect("equal")
    ax.autoscale_view()
    ax.legend(loc="upper right", fontsize=8)
    ax.set_title(os.path.basename(path))
    ax.set_xlabel("x [m]")
    ax.set_ylabel("z [m]")
    out_dir = os.path.join(PLOT_DIR)
    os.makedirs(out_dir, exist_ok=True)
    fig.savefig(os.path.join(out_dir, os.path.basename(path) + ".png"), dpi=120, bbox_inches="tight")
    plt.close(fig)

# ------------------------------------------------------------------- questionnaires

LIKERT_TEXT = {"brak": 0, "lekkie": 1, "umiarkowane": 2, "silne": 3}
VRSQ_OCULOMOTOR = ["ogólny dyskomfort", "zmęczenie", "zmęczenie oczu", "trudność z ostrym widzeniem"]
VRSQ_DISORIENTATION = ["ból głowy", "uczucie pełności", "nieostre widzenie", "zawroty głowy (przy", "wirowania"]
TLX_SCALES = ["wymaganie umysłowe", "wymaganie fizyczne", "presja czasu", "wykonanie", "wysiłek", "frustracja"]
TLX_KEYS = ["mental", "physical", "temporal", "performance", "effort", "frustration"]
REVERSED_SOUND_ITEMS = ["nieprzyjemny lub drażniący", "przeszkadzał mi"]


def norm(s):
    return " ".join((s or "").lower().split())


def find_col(cols, *needles):
    for c in cols:
        n = norm(c)
        if all(x in n for x in needles):
            return c
    return None


def likert_value(v):
    v = norm(v)
    if v in LIKERT_TEXT:
        return LIKERT_TEXT[v]
    try:
        return float(v.split()[0])
    except (ValueError, IndexError):
        return float("nan")


def grid_cols(cols, title_part):
    return [c for c in cols if "[" in c and title_part in norm(c.split("[")[0])]


def mean(vals):
    vals = [v for v in vals if not (isinstance(v, float) and math.isnan(v))]
    return sum(vals) / len(vals) if vals else float("nan")


def vrsq_score(r, cols):
    items = grid_cols(cols, "vrsq")
    if not items:
        return {}
    def pick(parts):
        out = []
        for p in parts:
            c = next((c for c in items if p in norm(c)), None)
            if c:
                out.append(likert_value(r.get(c)))
        return out
    o, d = pick(VRSQ_OCULOMOTOR), pick(VRSQ_DISORIENTATION)
    res = {}
    if len(o) == 4:
        res["oculomotor"] = sum(o) / 12.0 * 100.0
    if len(d) == 5:
        res["disorientation"] = sum(d) / 15.0 * 100.0
    if "oculomotor" in res and "disorientation" in res:
        res["total"] = (res["oculomotor"] + res["disorientation"]) / 2.0
    return res


def parse_pre(rows):
    out = {}
    if not rows:
        return out
    cols = list(rows[0].keys())
    code = find_col(cols, "kod uczestnika")
    for r in rows:
        pid = (r.get(code) or "").strip().upper()
        if not pid:
            continue
        rec = {"pre_timestamp": r.get(cols[0], "")}
        c = find_col(cols, "wiek"); rec["age"] = fnum(r.get(c)) if c else float("nan")
        c = find_col(cols, "płeć"); rec["sex"] = r.get(c, "") if c else ""
        c = find_col(cols, "ubytki słuchu"); rec["hearingLoss"] = r.get(c, "") if c else ""
        c = find_col(cols, "gorzej na jedno ucho"); rec["hearingAsymmetry"] = r.get(c, "") if c else ""
        c = find_col(cols, "szumów usznych"); rec["tinnitus"] = r.get(c, "") if c else ""
        c = find_col(cols, "słuchawek z dźwiękiem przestrzennym"); rec["spatialHeadphonesUse"] = r.get(c, "") if c else ""
        c = find_col(cols, "wykształcenie muzyczne"); rec["musicYears"] = fnum(r.get(c)) if c else float("nan")
        c = find_col(cols, "test kanałów"); rec["channelTest"] = r.get(c, "") if c else ""
        c = find_col(cols, "wada wzroku"); rec["vision"] = r.get(c, "") if c else ""
        c = find_col(cols, "zaburzenia równowagi"); rec["balanceDisorder"] = r.get(c, "") if c else ""
        c = find_col(cols, "choroby lokomocyjnej"); rec["motionSickness"] = r.get(c, "") if c else ""
        c = find_col(cols, "doświadczenie z vr"); rec["vrExperience"] = r.get(c, "") if c else ""
        for k, v in vrsq_score(r, cols).items():
            rec[f"vrsq_pre_{k}"] = v
        out[pid] = rec
    return out


def parse_post(rows):
    out = {}
    if not rows:
        return out
    cols = list(rows[0].keys())
    code = find_col(cols, "kod uczestnika")
    for r in rows:
        pid = (r.get(code) or "").strip().upper()
        if not pid:
            continue
        rec = {"post_timestamp": r.get(cols[0], "")}
        tlx = []
        for s, key in zip(TLX_SCALES, TLX_KEYS):
            c = next((c for c in cols if norm(c).startswith(s)), None)
            if c:
                v = fnum(r.get(c))
                rec[f"tlx_{key}"] = v
                tlx.append(v)
        rec["tlx_raw"] = mean(tlx) if len(tlx) == 6 else float("nan")
        blocks = {"komfort": "sound_comfort", "zrozumiałość": "sound_clarity", "przestrzenna": "sound_spatial",
                  "obecność słuchowa": "sound_presence", "zaufanie": "sound_trust"}
        for part, key in blocks.items():
            vals = []
            for c in grid_cols(cols, part):
                v = likert_value(r.get(c))
                if any(x in norm(c) for x in REVERSED_SOUND_ITEMS):
                    v = 8 - v  # 1..7 scale reversed
                vals.append(v)
            rec[key] = mean(vals)
        c = find_col(cols, "ile razy"); rec["selfCollisions"] = fnum(r.get(c)) if c else float("nan")
        c = find_col(cols, "skuteczność w unikaniu"); rec["selfEfficacy"] = fnum(r.get(c)) if c else float("nan")
        rec["mec_selfLocation"] = mean([likert_value(r.get(c)) for c in grid_cols(cols, "self-location")])
        rec["usefulness"] = mean([likert_value(r.get(c)) for c in grid_cols(cols, "użyteczność")])
        for k, v in vrsq_score(r, cols).items():
            rec[f"vrsq_post_{k}"] = v
        c = find_col(cols, "strategi"); rec["open_strategy"] = r.get(c, "") if c else ""
        c = find_col(cols, "zmienić w sposobie"); rec["open_soundChanges"] = r.get(c, "") if c else ""
        c = find_col(cols, "najtrudniejsze"); rec["open_hardest"] = r.get(c, "") if c else ""
        out[pid] = rec
    return out

# ----------------------------------------------------------------------------- main

PLOT_DIR = "plots"


def main():
    global PLOT_DIR
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--sessions", default="sessions", help="folder with session directories")
    ap.add_argument("--plan", default=None, help="plan.csv from New-StudyPlan.ps1")
    ap.add_argument("--pre", default=None, help="Google Forms CSV export of the PRE questionnaire")
    ap.add_argument("--post", default=None, help="Google Forms CSV export of the POST questionnaire")
    ap.add_argument("--out", default="analysis", help="output folder")
    ap.add_argument("--plots", action="store_true", help="draw a PNG per session (needs matplotlib)")
    ap.add_argument("--grid", type=float, default=0.25, help="path-planning cell size in metres")
    ap.add_argument("--radius", type=float, default=0.3, help="body radius used to inflate obstacles")
    args = ap.parse_args()

    os.makedirs(args.out, exist_ok=True)
    PLOT_DIR = os.path.join(args.out, "plots")

    dirs = sorted(d for d in (os.path.join(args.sessions, n) for n in os.listdir(args.sessions)) if os.path.isdir(d))
    if not dirs:
        sys.exit(f"No session folders in {args.sessions}")

    rows = []
    for d in dirs:
        try:
            rows.append(analyse_session(d, args.grid, args.radius, args.plots))
            print(f"ok   {os.path.basename(d)}")
        except Exception as e:  # keep going, report
            print(f"FAIL {os.path.basename(d)}: {e}", file=sys.stderr)

    session_cols = []
    for r in rows:
        for k in r:
            if k not in session_cols:
                session_cols.append(k)
    write_csv(os.path.join(args.out, "sessions.csv"), rows, session_cols)

    # --- participants: last completed session per participant (else last session), + plan + forms
    by_pid = defaultdict(list)
    for r in rows:
        by_pid[(r["participantId"] or "").upper()].append(r)
    plan = {}
    if args.plan and os.path.exists(args.plan):
        for p in read_csv(args.plan):
            plan[p["participant"].upper()] = p
    pre = parse_pre(read_csv(args.pre)) if args.pre else {}
    post = parse_post(read_csv(args.post)) if args.post else {}

    parts = []
    for pid, sess in sorted(by_pid.items()):
        completed = [s for s in sess if s["completed"] in (True, "true", "True")]
        chosen = (completed or sess)[-1]
        rec = dict(chosen)
        rec["sessionsRecorded"] = len(sess)
        rec["sessionsCompleted"] = len(completed)
        if pid in plan:
            rec["plan_condition"] = plan[pid].get("condition", "")
            rec["conditionMatchesPlan"] = plan[pid].get("condition", "") == rec.get("condition", "")
        rec.update(pre.get(pid, {}))
        rec.update(post.get(pid, {}))
        if "vrsq_pre_total" in rec and "vrsq_post_total" in rec:
            rec["vrsq_delta_total"] = rec["vrsq_post_total"] - rec["vrsq_pre_total"]
        parts.append(rec)
    for pid in set(pre) | set(post):
        if pid not in by_pid:
            rec = {"participantId": pid, "sessionsRecorded": 0}
            rec.update(pre.get(pid, {}))
            rec.update(post.get(pid, {}))
            parts.append(rec)
    part_cols = []
    for r in parts:
        for k in r:
            if k not in part_cols:
                part_cols.append(k)
    write_csv(os.path.join(args.out, "participants.csv"), parts, part_cols)

    print(f"\n{len(rows)} sessions, {len(parts)} participants -> {args.out}/sessions.csv, participants.csv")
    if args.plots:
        print(f"plots -> {PLOT_DIR}")


if __name__ == "__main__":
    main()

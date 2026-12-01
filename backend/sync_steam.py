#!/usr/bin/env python3
"""
Steam 版本监听与增量下载调度器（基于 SteamRE/DepotDownloader）
参考: https://github.com/SteamRE/DepotDownloader
用法:
  python3 sync_steam.py --app-id 2507950 --depot-id 2507951 --out ./paks
"""
import argparse
import json
import subprocess
import sys
from pathlib import Path


def build_filelist(path: Path) -> None:
    """只拉取贴图与包体索引文件，跳过视频/音频等无关大文件。"""
    patterns = [
        "regex:.*\\.pak$",
        "regex:.*\\.utoc$",
        "regex:.*\\.ucas$",
    ]
    path.write_text("\n".join(patterns) + "\n", encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description="增量同步 Steam 游戏包体并触发 CUE4Parse 提取")
    parser.add_argument("--app-id", default="2507950", help="Steam AppID，三角洲行动为 2507950")
    parser.add_argument("--depot-id", required=True, help="目标 Depot ID（可通过 SteamDB 查询）")
    parser.add_argument("--out", default="./paks", help="DepotDownloader 输出目录")
    parser.add_argument("--config", default="config.json", help="CUE4Parse 提取器配置文件")
    parser.add_argument("--depot-downloader", default="DepotDownloader", help="DepotDownloader 可执行文件路径")
    args = parser.parse_args()

    out_dir = Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    filelist = out_dir / "filelist.txt"
    build_filelist(filelist)

    cmd = [
        args.depot_downloader,
        "-app", str(args.app_id),
        "-depot", str(args.depot_id),
        "-filelist", str(filelist),
        "-dir", str(out_dir),
        "-max-downloads", "8",
    ]
    print("[Sync] 执行:", " ".join(cmd))
    res = subprocess.run(cmd, check=False)
    if res.returncode != 0:
        print(f"[Error] DepotDownloader 退出码: {res.returncode}", file=sys.stderr)
        return res.returncode

    print("[Extract] 开始运行 CUE4Parse 无头提取...")
    ext = subprocess.run(["dotnet", "run", "-c", "Release", "--", args.config], check=False)
    return ext.returncode


if __name__ == "__main__":
    raise SystemExit(main())

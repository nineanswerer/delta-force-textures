#!/usr/bin/env python3
"""
零密钥公开游戏资产同步脚本（无需 Steam 账号、AES 密钥或 Cloudflare R2）
自动从官方/社区公开 API 拉取最新版本贴图索引并生成 data/manifest.json：
- 三角洲行动 (BWIKI 公开图鉴): https://wiki.biligame.com/deltaoperation2024/api.php
- 无畏契约 (Valorant-API): https://valorant-api.com/
- 英雄联盟 (Riot Data Dragon): https://ddragon.leagueoflegends.com/
"""
import json
import urllib.request
from datetime import datetime, timezone
from pathlib import Path

UA = "Mozilla/5.0 (compatible; DeltaForceTexturesHub/1.0)"


def fetch_json(url: str):
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=20) as resp:
        return json.loads(resp.read().decode("utf-8"))


def infer_df_category(name: str) -> str:
    low = name.lower()
    if any(k in low for k in ["weapon", "gun", "m4", "ak", "awm", "vector", "枪", "步枪", "狙"]):
        return "武器涂装"
    if any(k in low for k in ["af_", "am_", "luna", "alexei", "wolf", "stinger", "干员", "红狼", "蜂医", "露娜"]):
        return "干员角色"
    if any(k in low for k in ["map", "地图", "大坝", "航天", "巴克什"]):
        return "战场地图"
    return "图鉴资产"


def main() -> int:
    out_dir = Path("data")
    out_dir.mkdir(parents=True, exist_ok=True)
    assets = []

    # 1. Delta Force (BWIKI MediaWiki public allimages API - zero login)
    df_count = 0
    try:
        df_res = fetch_json(
            "https://wiki.biligame.com/deltaoperation2024/api.php"
            "?action=query&list=allimages&ailimit=100&format=json"
        )
        for img in df_res.get("query", {}).get("allimages", []):
            name = img.get("name", "")
            url = img.get("url", "")
            if not url or "localcopy" in name.lower():
                continue
            ext = name.rsplit(".", 1)[-1].upper() if "." in name else "PNG"
            assets.append({
                "id": f"df-wiki-{df_count:03d}",
                "game": "三角洲行动",
                "name": name,
                "zhName": name.rsplit(".", 1)[0].replace("_", " "),
                "category": infer_df_category(name),
                "resolution": max(int(img.get("width") or 0), int(img.get("height") or 0)) or 512,
                "channel": "UI Sprite",
                "format": f"{ext} (BWIKI CDN)",
                "pak": "wiki.biligame.com",
                "path": f"/DeltaForce/BWIKI/{name}",
                "build": (img.get("timestamp") or "live")[:10],
                "isNew": True,
                "hash": img.get("sha1", "")[:32],
                "imageUrl": url,
            })
            df_count += 1
    except Exception as exc:
        print(f"[Warn] 三角洲行动 BWIKI 同步失败: {exc}")

    # 2. Valorant Skins (zh-CN)
    val_ver = fetch_json("https://valorant-api.com/v1/version")["data"]["version"]
    val_skins = fetch_json("https://valorant-api.com/v1/weapons/skins?language=zh-CN")["data"]
    for item in val_skins[:80]:
        icon = item.get("displayIcon")
        if not icon:
            continue
        assets.append({
            "id": f"val-{item['uuid'][:8]}",
            "game": "无畏契约",
            "name": item["uuid"],
            "zhName": item["displayName"],
            "category": "武器涂装",
            "resolution": 512,
            "channel": "UI Sprite",
            "format": "PNG (Public CDN)",
            "pak": "valorant-api.com",
            "path": f"/Valorant/{val_ver}/WeaponSkins/{item['displayName']}",
            "build": val_ver,
            "isNew": True,
            "hash": item["uuid"].replace("-", ""),
            "imageUrl": icon,
        })

    # 3. League of Legends Champions (zh_CN)
    lol_versions = fetch_json("https://ddragon.leagueoflegends.com/api/versions.json")
    lol_ver = lol_versions[0]
    lol_champs = fetch_json(f"https://ddragon.leagueoflegends.com/cdn/{lol_ver}/data/zh_CN/champion.json")["data"]
    for key, champ in list(lol_champs.items())[:60]:
        img_file = champ["image"]["full"]
        assets.append({
            "id": f"lol-{key.lower()}",
            "game": "英雄联盟",
            "name": img_file,
            "zhName": f"{champ['name']} · {champ['title']}",
            "category": "角色图标",
            "resolution": 120,
            "channel": "UI Sprite",
            "format": "PNG (Data Dragon)",
            "pak": "ddragon.leagueoflegends.com",
            "path": f"/LoL/{lol_ver}/Champion/{key}",
            "build": lol_ver,
            "isNew": True,
            "hash": key.lower(),
            "imageUrl": f"https://ddragon.leagueoflegends.com/cdn/{lol_ver}/img/champion/{img_file}",
        })

    manifest = {
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "sources": {
            "deltaForce": f"BWIKI ({df_count} items)",
            "valorant": val_ver,
            "lol": lol_ver,
        },
        "count": len(assets),
        "assets": assets,
    }
    (out_dir / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    print(f"[Done] 已同步 {len(assets)} 条公开游戏贴图记录 (DeltaForce={df_count}, Valorant={val_ver}, LoL={lol_ver})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

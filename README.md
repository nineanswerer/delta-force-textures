# Delta Force Textures Hub（三角洲行动贴图归档站）

前后端一体化仓库：
- `index.html`：基于 Google **Modern Web Guidance (Baseline 2024)** 规范构建的贴图浏览器前端（原生 `<dialog closedby="any">`、Popover + Anchor Positioning、View Transitions、`@container`、`oklch()`）。
- `backend/`：基于 `CUE4Parse` + `DepotDownloader` 的无头贴图提取与 SHA-256 去重后端。
- `.github/workflows/auto-extract-sync.yml`：每 6 小时自动从 Steam CDN 增量拉取并解包上传至 Cloudflare R2 的云端工作流（无需本地安装游戏）。

## 快速上线（3 步）
1. 在 GitHub 新建仓库后，将本压缩包解压出的所有文件（含 `.github/` 与 `index.html`）上传或 `git push` 至 `main` 分支。
2. 前往仓库 **Settings → Pages**，选择 `Deploy from a branch` → `main` 分支根目录 `/`，保存后即可访问在线前端页面。
3. 在 **Settings → Secrets and variables → Actions** 填入 `STEAM_USER`、`STEAM_PASS`、`DELTA_FORCE_AES_KEYS` 及 Cloudflare R2 凭证，手动触发一次 `Actions` 后，在网页顶部 **“连接后端数据 ▾”** 填入 R2 公开域名即可加载全量真实贴图。

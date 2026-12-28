# Plain Craft Launcher (PCL-Fork)

> **本项目是第三方基于 [Meloong-Git/PCL](https://github.com/Meloong-Git/PCL) 独立进行的二次创作，并非 PCL 官方作品。**
> 原作者为龙腾猫跃（LTCat），请优先支持[官方版本](https://meloong.com/pcl)。
> 本仓库与官方无任何隶属关系，官方不对本分支的任何问题负责。
> 若需反馈 PCL 本身的问题，请前往[官方仓库](https://github.com/Meloong-Git/PCL/issues)。

本分支的修改包括：合并上游 2.99.2.0 的稳定性修复并保留 Minecraft 下载与整合包安装能力、隐藏正版登录入口、解除主题限制、支持通过「检查更新」按钮读取仓库 `update.json` 并查看完整更新日志；3.00.1.0 新增更新清单校验、实例健康检查与崩溃急救、可复现实例清单、Mod 依赖图预检、无头 CLI、下载调度与共享缓存、主题/插件/工作流扩展、隐私优先本地智能诊断共 8 项能力（当前版本 3.00.1.0）。自定义项说明见下列章节。

[![Stars](https://img.shields.io/github/stars/Meloong-Git/PCL?style=flat&logo=data:image/svg%2bxml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZlcnNpb249IjEiIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiI+PHBhdGggZD0iTTggLjI1YS43NS43NSAwIDAgMSAuNjczLjQxOGwxLjg4MiAzLjgxNSA0LjIxLjYxMmEuNzUuNzUgMCAwIDEgLjQxNiAxLjI3OWwtMy4wNDYgMi45Ny43MTkgNC4xOTJhLjc1MS43NTEgMCAwIDEtMS4wODguNzkxTDggMTIuMzQ3bC0zLjc2NiAxLjk4YS43NS43NSAwIDAgMS0xLjA4OC0uNzlsLjcyLTQuMTk0TC44MTggNi4zNzRhLjc1Ljc1IDAgMCAxIC40MTYtMS4yOGw0LjIxLS42MTFMNy4zMjcuNjY4QS43NS43NSAwIDAgMSA4IC4yNVoiIGZpbGw9IiNlYWM1NGYiLz48L3N2Zz4=&logoSize=auto&label=Stars&labelColor=444444&color=eac54f)](https://github.com/Meloong-Git/PCL/)
[![Issues](https://img.shields.io/github/issues/Meloong-Git/PCL?style=flat&label=Issues&labelColor=444444&color=1F883D)](https://github.com/Meloong-Git/PCL/issues)
[![哔哩哔哩](https://img.shields.io/badge/动态-BiliBili-00A4DB?style=flat&labelColor=444444&logoSize=auto)](https://space.bilibili.com/11343203/dynamic)
[![爱发电](https://img.shields.io/badge/赞助-爱发电-946ce6?style=flat&labelColor=444444&logoSize=auto)](https://meloong.com/afd/a/LTCat)

包含 PCL 的大部分源代码，包括 UI 库、动画模块、下载模块、Minecraft 启动模块等！<br/>
代码并不是实时更新的，它会在每次 PCL 发布更新时同步一次。<br/>
非常感谢社区的大力支持！

<br/>

### 自动构建与更新清单

- 推送 `build-*` 标签：仅触发 Debug/Release 构建并上传构建产物。
- 推送 `vX.X.X-fork` 标签（且源码 `VersionBaseName` 为 `X.X.X`）：自动完成 Debug/Release 构建、创建正式 Release，并更新 `main` 分支的 `update.json`（含版本、版本码、Release/Debug SHA256）；若 `changelog.md` 尚无该版本记录，会自动追加。
- Release 产物命名为 `Plain Craft Launcher 2.exe`，Debug 产物命名为 `Plain Craft Launcher 2_Debug.exe`。
- 也可在 Actions 页面手动运行 Build 并填写 `release_tag`（例如 `v3.00.1.0-fork`）来复用发布与更新清单流程。

### 相关资源
- [PCL 下载](https://meloong.com/pcl)：下载可免费使用的正式版 PCL！
- [PCL 功能投票](https://github.com/Meloong-Git/PCL/discussions/2)：来参加投票吧，开发者会优先处理票数较高的项目！
- [帮助文档库](https://github.com/LTCatt/PCL2Help)：PCL 内置帮助文档的存储库
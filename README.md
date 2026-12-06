# BiliSaber

Beat Saber 1.40.8 的 B站直播弹幕插件，当前版本为 **0.3.7**。从主菜单左侧 Mods 列表中的 **BiliSaber** 管理全部功能；管理页只替换左侧窗口，中央菜单与歌单保持原位。登录、直播检测和收发均在游戏进程中完成，不需要独立 EXE、桌面助手、命名管道或额外的 .NET Desktop Runtime。

## 使用

1. 安装 BSIPA 4.3.5+ 和 BSML 1.12.0+。
2. 从 [v0.3.7 Release](https://github.com/1000Delta/BiliSaber/releases/tag/v0.3.7) 下载 `BiliSaber-0.3.7-bs1.40.8.zip`，解压到 1.40.8 游戏实例的根目录。
3. 启动游戏，在主菜单左侧的 **Mods → BiliSaber** 打开游戏内管理页；不使用 Mod Settings，不进入游戏选项应用／重载流程。
4. 在管理页点击“扫码登录”。此时电脑上的游戏镜像／投屏窗口临时显示二维码，用哔哩哔哩 App 扫码并在手机上确认。全部按钮仍在游戏内部 UI 操作。
5. 登录后自动识别本人直播间；未开播时头显内没有弹幕框，每 **60 秒**检测一次；确认开播后显示，确认下播后隐藏。

管理页顶部“返回 Mod 列表”恢复原左侧面板。页面布局在切换左侧窗口前完成解析；若发生解析错误，保留原菜单，不开启全局界面切换。

左侧管理页分为“账号／弹幕／快捷回复／位置”四页。账号页在登录后显示当前昵称、UID、直播间号和开播状态。

镜像窗口没有账号面板、按钮、输入框或常驻入口，不更改鼠标、光标和输入法状态。它只在管理页明确发起扫码登录且获得有效二维码后显示二维码；登录完成、取消、过期、失败、离开管理页或进入打歌时均隐藏。启动与恢复已有登录态不会显示任何镜像浮窗。

直播时，弹幕框沿以玩家站位为中心的菜单内侧弧线摆在右上方，使用一层半透明底色。消息左对齐，同一 UID 使用固定的浅色。在左侧 **Mods → BiliSaber → 弹幕** 可以关闭“打歌时显示弹幕”。

主菜单、选歌和暂停时可拖动弹幕框顶部调整位置。也可以在 **Mods → BiliSaber → 位置** 分别调整距离、左右角度和高度。位置自动保存，点击「重置位置」可回到默认的右上方。

弹幕框底部的“回复”会打开输入界面。选择预设只会填入草稿，也可以手动输入或粘贴，再点击发送。在 **Mods → BiliSaber → 快捷回复** 可新增、编辑、删除预设。旧版保存在 `replies.json` 的预设会自动加载。

连接本人直播间后，从菜单开始打歌会自动发送一条 `[!bsr 12345] 歌名` 格式的弹幕。暂停、继续和重试时不会重复播报。自定义谱面按哈希优先查询已安装的 SongDetailsCache，缓存未命中时查询 BeatSaver，查不到编号时只发送歌名。歌名过长时会缩短，以便在一条弹幕里保留编号。

## GitHub Actions 打包

在 **Actions → Package BiliSaber → Run workflow** 手动运行。工作流用固定版本的 Beat Saber 1.40.8 编译引用、BSIPA 和 BSML 构建并运行检查。从 **Artifacts** 下载 ZIP 和 SHA-256 校验文件。归档里只有插件 DLL 和第三方声明文件。

在 `main` 上运行并勾选发布选项时，Actions 会发布该次构建的 ZIP 和校验文件。发布前把 `RELEASE.md` 首行和插件清单更新为同一个版本。

## 收发与登录状态

- 采用 B站网页扫码登录及直播间网页 API，不需要开放平台应用或额外申请直播权限。
- 网页会话在游戏内由独立网络组件管理，凭据以当前 Windows 用户的 DPAPI 加密保存至 `UserData/BiliSaber/account.session`；快捷回复保存为同目录的 `replies.json`。
- 升级时可以读取旧版 `%LOCALAPPDATA%/BiliSaber` 的加密登录态；退出账号会清除新旧两处保存的凭据，不会影响浏览器或手机上的登录。
- WebSocket 使用网页协议 v2，支持 zlib 解压、30 秒心跳、鉴权与断线重连。无需外部 Brotli 运行库。
- 发送后等待匹配的本人弹幕广播。优先用消息 ID，其次按房间、UID、内容和时间窗口匹配；HTTP 接受不直接标记成功。
- 广播确认等待最长 10 秒。断线、超时或不确定结果保留草稿，不自动重发。
- 网络请求和扫码轮询不阻塞 Unity 主线程。二维码纹理和界面仅在主线程更新。消息历史保留 100 条，头显中显示最近 6 条。

## 构建与安装到本机

开发需要 .NET SDK 6、.NET Framework 4.7.2 targeting pack 和已安装模组的 1.40.8 实例；打开 `BiliSaber.sln`，或运行：

```powershell
./build.ps1 -GameDir 'C:\Users\你的用户名\BSManager\BSInstances\1.40.8'
./install.ps1 -GameDir 'C:\Users\你的用户名\BSManager\BSInstances\1.40.8'
```

`build.ps1` 只打包游戏插件。QRCoder 内置在 DLL 中，插件运行时复用游戏已有的 Newtonsoft.Json。核心测试项目使用 .NET 6，不是需要启动或安装的产品程序。检查包含 BSIPA 入口发现、主菜单入口而非 Mod Settings、管理按钮绑定、镜像无交互控件，以及二维码在成功／取消／过期／异常等状态下的清理。

安装脚本会验证游戏版本、备份旧 DLL、校验新 DLL 的 SHA-256，并移除旧版助手已安装的七个程序文件；不会删除其他用户文件或登录凭据。安装前请关闭游戏及旧助手。

## 验证状态

验证记录见 [VALIDATION.md](VALIDATION.md)。0.3.0 实测发现不支持的滚动容器标签导致界面切换中断；0.3.1 使用本机 BSML 支持的标签，并通过 HMUI 左侧窗口 API 展示管理页。自动化检查不会登录真实账号或发送直播弹幕。

字号设置、屏蔽词和完整历史浏览尚未实现。

源码分为 `Plugin/`（Unity / BSML 与镜像窗口界面）、`Core/`（游戏内收发和登录逻辑）、`Shared/`（状态与发送数据）和 `Tests/`。旧版架构记录保留在 `VALIDATION-0.1.0.md`。

实现参考：[网页弹幕接收](https://github.com/xfgryujk/blivedm)、[B站播放器接口说明](https://live.bilibili.com/p/html/bilibili-live-player/docs/player-h5.html)、[BSML](https://github.com/monkeymanboy/BeatSaberMarkupLanguage)、[QRCoder](https://github.com/codebude/QRCoder)。

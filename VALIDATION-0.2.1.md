# BiliSaber 0.2.1 单插件验证（旧交互记录）

日期：2026-11-28（Asia/Shanghai）。目标为本机 BSManager 的 Beat Saber 1.40.8，BSML 1.12.5+bs.1.40.0。

## 架构

已移除独立 WPF 助手项目及 IPC；网络、扫码登录、DPAPI 凭据保存和发送确认直接编译进 `BiliSaber.dll`。二维码编码库以资源形式内置；游戏镜像窗口用 Unity IMGUI 绘制二维码和中文草稿输入，头显弹幕继续使用 BSML。

## 已通过

- 单插件项目编译通过，零警告、零错误。生产程序集目标为 net472，不需要 .NET 6 / Desktop Runtime。
- 47 项检查通过：状态隐藏规则、60 秒轮询、WBI 固定向量、压缩包与 zlib 校验、解压限制、弹幕纯文本解析、广播匹配及提前收到广播的竞态、同步草稿状态、DPAPI 加密与原子替换、登录恢复入口、快捷回复保存，以及 BSIPA 入口命名空间与 OnStart 发现规则。
- 对实际生成的 net472 插件程序集进行检查：没有助手、额外核心 DLL 或 QRCoder DLL 的程序集引用；包含内置二维码资源；实际程序集能解析 zlib 数据、生成带 quiet zone 的二维码矩阵。
- 用户交互和二维码纹理更新均在 Unity 主线程进行；网络及二维码扫码轮询运行于后台任务。镜像窗口的异步登录状态按帧读取，避免布局阶段发生跨线程状态变更。

## 尚需实机验证

0.2.0 的实际游戏日志确认报错 `No plugin found in the manifest namespace (BiliSaber)`，原因是入口类错误地位于 `BiliSaber.Plugin`。0.2.1 已将入口类移至 `BiliSaber`，补充加载器规则检查及设置入口／镜像面板的单次成功日志。

2026-11-28 用户重启 1.40.8 后，实际读取 `Logs/_latest.log` 确认：02:58:42 出现 `BiliSaber 0.2.1 started`，02:58:43 出现 `Rendered BiliSaber mirror account panel`，02:58:48 出现 `Registered BiliSaber Mod Settings entry`。未再出现 BiliSaber 命名空间拒绝加载错误。由此已验证 BSIPA 实际加载、Unity 镜像面板绘制和 Mod Settings 注册。

手机扫码确认、Unity Mono 下的 HTTPS / WebSocket 连接、本人房间状态、真实广播回读、中文输入法与 VR 控制器交互尚需用户测试。已验证面板绘制与入口注册，尚未通过截图或手机扫描验证二维码的最终显示。

自动化测试未使用真实账号，未向任何直播间发送弹幕。旧版助手的验证记录见 `VALIDATION-0.1.0.md`。

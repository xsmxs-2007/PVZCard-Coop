# PVZCard 联机 Mod

为 PVZCard Windows 版制作的非官方 BepInEx 联机插件。房间最多 8 人，支持局域网发现、IP 直连和 WebRTC P2P。适配启动时显示为 **0.4.3** 的 Windows x64 游戏版本。

- 全队投票走同一张地图，可用画笔标注路线。每位玩家独立选牌、购买商品和领取奖励。
- 战斗共享敌人的血量、护甲和异常状态。全员准备后推进回合，等待期间可以撤回准备。
- 在游戏本体的卡组界面查看队友牌组和遗物，并在战斗中通过本体战场观战。
- 联机中断后可重连原席位。P2P 还支持在对局中重新交换邀请和应答。
- 从 2.6.2 起，Android 0.11.0 客机可通过局域网加入 Windows 房间，接收普通波次生成、预览及重连快照。

## 安装和联机

1. 安装 [BepInEx 5.4.23.6 Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)，将其文件解压到 `PVZCard.exe` 所在目录。
2. 在本仓库的 Releases 下载 Windows Mod 的 ZIP，将其中的 `BepInEx` 合并到游戏同名目录。
3. 启动游戏，点主菜单的「联机大厅」。房主创建房间，队友可通过「附近房间」或「地址加入」进入。
4. 跨网络 P2P 需要双方使用 2.5.0 或更新版本。房主点「P2P 联机」生成邀请，队友选「P2P 加入」，打开配对窗口粘贴邀请并回传应答。房主粘贴应答后，队友即可入房。每位队友需要一份单独的邀请。

P2P 使用 WebRTC 和 STUN 寻找直连路径。部分 NAT 和网络策略可能阻止直连。详细操作见 [安装说明](安装说明.txt)。

## 从源码构建

准备 .NET SDK 8 或更新版本、Windows x64 游戏副本，并在游戏目录装好 BepInEx。使用 PowerShell 在仓库根目录运行，替换示例中的游戏路径。

```powershell
.\scripts\Get-P2pDependency.ps1
dotnet build .\PVZCard.Coop.Windows.csproj -c Release '-p:GameRoot=C:\Games\PVZCard'
```

依赖脚本会下载并校验固定版本的 libdatachannel。已有上游 ZIP 时，可用 `-ArchivePath` 指向该文件。构建输出位于 `bin/Release/netstandard2.1/`，把输出中的 `PVZCard.Coop.Windows.dll` 和整个 `p2p` 目录放入 `BepInEx/plugins/PVZCardCoop/`。Windows 上的 WebRTC 原生库需要 x64 Visual C++ 运行库。

## 项目撰稿人

- **ZuoZheGieGie（ZuoZh）** 编写了原版 PVZCard 局域网联机补丁，为本项目提供了房间连接与联机同步的基础代码。[GitHub 主页](https://github.com/ZuoZheGieGie) · [原版发布记录](docs/upstream/pvzcard-lan-coop-2.2.0-2.2.1.txt)

## 许可

联机插件源码采用 [MIT 许可](LICENSE.txt)。P2P 组件遵循 [libdatachannel 及其依赖的原许可](p2p/第三方组件.txt)。游戏本体、游戏程序集和素材由使用者自行取得，权利归各自权利人所有。

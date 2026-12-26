# PVZCard 联机 Mod

适配 PVZCard **0.4.3** 的非官方 BepInEx 联机插件，支持 **Windows x64** 和 **Android ARM64**。房间最多 8 人，支持局域网发现、IP 直连和 WebRTC P2P。配套安装包可从 [GitHub Releases](https://github.com/xsmxs-2007/PVZCard-Coop/releases) 下载。

- 全队投票走同一张地图，可用画笔标注路线。每位玩家独立选牌、购买商品和领取奖励。
- 战斗共享敌人的血量、护甲和异常状态。全员准备后推进回合，等待期间可以撤回准备。
- 在游戏本体的卡组界面查看队友牌组和遗物，并在战斗中通过本体战场观战。
- 联机中断后可重连原席位。P2P 还支持在对局中重新交换邀请和应答。
- 房主可以命名多个联机存档，从本体设置保存，并在房间中用箭头选择历史存档。

## 房间玩法
房主创建房间后，可在开局前分别开启「卡牌交易」「幽灵模式」「团队遗物」。三项默认关闭，开局后锁定。使用这些玩法时，请全员更新到 Windows 2.6.24 或 Android 0.12.28。

- 卡牌交易　双方回到地图后，在「联机队伍」点队友旁的「交易」，各选一张友方卡牌并确认。改牌后须重新确认。绘画卡和状态牌不可交换。全队同时只能进行一笔交易，交易期间暂停移动和存档。任一方可以在双方确认前取消，90 秒无操作自动取消。
- 幽灵模式　阵亡后点存活队友旁的「支援」。初始有 1 点能量，每回合恢复 1 点，上限 6 点，本场结束清空。消耗 1 点赠送 1 阳光，2 点给对方场上所有友方单位加 2 护甲，3 点让对方抽 1 张牌。
- 团队遗物　精英或 Boss 战胜利后，全队回到地图投票。票多者获选，平票时优先房主所选。每场战斗开始时，晨光露珠加 1 阳光，三叶书签多抽 1 张，金盏花盆加 10 金币。全员生效，同种可叠加。地图上点自己名字旁的「团队遗物」可查看，点「投票」可继续未完成的投票。遗物随房主存档保存，续玩时需再次开启才会生效。

## 安装和联机

### Windows

1. 安装 [BepInEx 5.4.23.6 Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)，将其文件解压到 `PVZCard.exe` 所在目录。
2. 在本仓库的 Releases 下载 Windows Mod 的 ZIP，将其中的 `BepInEx` 合并到游戏同名目录。
3. 启动游戏，点主菜单的「联机大厅」。房主创建房间，队友可通过「附近房间」或「地址加入」进入。
4. 跨网络 P2P 需要双方使用 2.5.0 或更新版本。房主点「P2P 联机」生成邀请，队友选「P2P 加入」，打开配对窗口粘贴邀请并回传应答。房主粘贴应答后，队友即可入房。每位队友需要一份单独的邀请。

P2P 使用 WebRTC 和 STUN 寻找直连路径。部分 NAT 和网络策略可能阻止直连。局域网与 P2P 均在后台发送联机消息。网络积压时先处理回合、存档等有序消息，观战保留较新的战场快照。详细操作见 [安装说明](安装说明.txt)。

### Android

安装游戏和 NextBep 的 BepInEx Android Launcher，然后在 Launcher 选中 PVZCard 并导入 `.bal` 整合包。手动安装时，将 Android ZIP 内的插件 DLL 和 `p2p` 目录放入现有整合包的 `plugins`。支持 Android 9+ 的 ARM64 设备。 [手机安装说明](android/安装说明.txt) · [NextBep 启动器](https://github.com/NextBep/BepInEx.Android.Launcher/blob/main/README.zh-CN.md)

Windows 2.6.20 和 Android 0.12.24 都支持跨平台存档和续玩。全队回到地图后，房主可以从局内设置保存，或返回主菜单时保存。重开时由房主在「继续」页选择存档，队友使用原玩家档案加入并准备。

在联机大厅点「切换档案」，可选择已有档案、新建、改名或复制档案。每个本地档案都有独立 UUID，房间存档按 UUID 保存玩家进度，改名后仍能找回原席位，同名档案各自保留进度。跨设备使用时复制档案并在新设备导入。

旧版单档案会保留 UUID 并转入列表。没有 UUID 的 Windows 旧存档请先用原昵称继续一次。升级 Android 整合包时保留旧联机配置，以便识别原检查点。

观战时，Windows 将鼠标移到队友场上的卡牌，Android 点按卡牌，即可打开游戏本体的卡牌说明。观战双方使用上述版本或更新版本时可查看队友卡牌的实际技能说明。

## 从源码构建

准备 .NET SDK 8 或更新版本、Windows x64 游戏副本，并在游戏目录装好 BepInEx。使用 PowerShell 在仓库根目录运行，替换示例中的游戏路径。

```powershell
.\scripts\Get-P2pDependency.ps1
dotnet build .\PVZCard.Coop.Windows.csproj -c Release '-p:GameRoot=C:\Games\PVZCard'
```

依赖脚本会下载并校验固定版本的 libdatachannel。已有上游 ZIP 时，可用 `-ArchivePath` 指向该文件。构建输出位于 `bin/Release/netstandard2.1/`，把输出中的 `PVZCard.Coop.Windows.dll` 和整个 `p2p` 目录放入 `BepInEx/plugins/PVZCardCoop/`。Windows 上的 WebRTC 原生库需要 x64 Visual C++ 运行库。

Android 工程位于 `android/`，需要 .NET SDK 10、NextBep 的 BepInEx IL2CPP `core`，以及用同一手机游戏版本生成的 `interop` 程序集。将下面的路径替换为自己的目录。

```powershell
dotnet build .\android\PVZCard.Coop.Android.csproj -c Release '-p:BepInExCoreDir=C:\PVZCard\BepInEx\core' '-p:GameInteropDir=C:\PVZCard\BepInEx\interop'
```

Android DLL 生成到 `android/bin/Release/`。P2P 使用发行包随附的 ARM64 `p2p` 目录，原生库的构建配置见 [第三方组件说明](android/p2p/第三方组件.txt)。

# Contributors

- **ZuoZheGieGie（ZuoZh）** 编写了原版 PVZCard 局域网联机补丁，为本项目提供了房间连接与联机同步的基础代码。[GitHub 主页](https://github.com/ZuoZheGieGie) · [原版发布记录](docs/upstream/pvzcard-lan-coop-2.2.0-2.2.1.txt)

## 许可

联机插件源码采用 [MIT 许可](LICENSE.txt)。P2P 组件遵循 [libdatachannel 及其依赖的原许可](p2p/第三方组件.txt)。游戏本体、游戏程序集和素材由使用者自行取得，权利归各自权利人所有。

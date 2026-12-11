<p align="center"><img src="assets/app.png" width="112" alt="x2switch icon"></p>

# x2switch

将 Windows 上的 Clash / Mihomo 代理分享为独立无线热点，供手机和 Nintendo Switch 2 使用。

[下载 Windows 版](https://github.com/Jeremy-Jia/x2switch/releases/latest) · [兼容性说明](docs/Compatibility.md) · [版本记录](CHANGELOG.md)

## 功能

- 选择已联网的有线或无线接口作为上游，选择另一块无线网卡提供热点。
- 连接正在运行的 Clash Verge Rev / Mihomo，选择声明支持 UDP 的代理节点。
- 设置热点名称、密码、频段和共享时长。
- 支持 Windows 移动热点与传统 Hosted Network；检查实际 AP 物理网卡，避免误用上游网卡。
- 启动前备份，停止、定时结束或关闭客户端时恢复原共享、代理策略与热点设置。
- 异常退出后从历史备份发现未完成会话；启动时可先确认清理本应用遗留的 ICS，失败启动不会遮住恢复入口。
- 启动及运行时复查 ICS、TUN、代理策略与 IPv4 转发；界面区分本机网关状态和需在手机上确认的联网结果。
- 热点密码与恢复凭据使用当前用户的 Windows DPAPI 加密，不导出 Clash 订阅或节点认证信息。
- 参考 [ORBIT Hardware Monitor](https://github.com/Jeremy-Jia/ORBIT-Hardware-Monitor) 的深色界面，默认 Xbox 绿 `#9BF00B`，另提供冰川蓝、电光紫和琥珀橙。
- 原创多尺寸 Windows 图标，包含 EXE 图标和窗口图标。

## 网络路径

```text
手机 / Switch 2
      │
独立 USB 无线网卡 / AP
      │
Windows ICS 私网接口
      │
Mihomo TUN / ICS 公网端
      │
所选代理节点
      │
所选物理上游接口 → 家庭路由器 → Internet
```

应用启动时将当前 Mihomo 暂时切为全局模式并绑定所选上游，因此电脑本机新建的代理连接也会受影响。原有连接可能继续沿用之前的策略。停止后恢复原模式、原 GLOBAL 节点及出口绑定，不覆盖原订阅和规则。

## 使用

要求 Windows 11 24H2 或更新版本、Windows x64，以及已运行服务模式的 Clash Verge Rev / Mihomo。使用系统自带的 .NET Framework 4.8 和 Windows PowerShell，不需要安装额外热点软件。

1. 从 **Releases** 下载 `x2switch-版本号-windows-x64.zip`，先解压完整文件夹。
2. 双击 `x2switch.exe`。保持 `Theme.xaml`、`gateway.ps1` 和 `tethering.ps1` 与 EXE 位于同一目录。
3. 选择已联网的上游、另一块无线网卡和代理节点。
4. 设置热点名称与密码，选择热点方式、可用频段和共享时长。
5. 点击“启动代理热点”，检查变更说明并确认 Windows UAC。
6. 手机或 Switch 设置为 **IP 自动、DNS 自动、代理服务器关闭**，然后连接热点。
7. 完成后点击“停止并恢复”。

密码为 8–63 位可打印 ASCII 字符；留空沿用所选热点方式原有的密码。“在本机加密记住”只在当前账户中保存加密值。

### 频段与网卡兼容性

Windows 移动热点按接口能力列出自动、2.4 GHz、5 GHz，只有报告支持时才会显示 6 GHz；启动时仍会核实热点的实际物理归属。

传统 Hosted Network 的频段由驱动决定，不能可靠强制指定。应用显示驱动报告的实际频段。UGREEN AIC `6.40.60.210` 在开发机上存在现代移动热点选卡限制；已验证可用的是传统模式，驱动自动选择 5 GHz。详见[兼容性说明](docs/Compatibility.md)。

网页联网不等于游戏 P2P 或 NAT 类型已通过。Switch 2 的 eShop、多人联机及 NAT 类型需要在真实设备上测试。

## 记录与恢复

当前用户的数据位于 `%LOCALAPPDATA%\x2switch`。每个会话有独立的恢复备份和状态记录；凭据字段使用 DPAPI 保护。若恢复未完整完成，界面会提供“恢复上次会话”。

应用不接管已有 ICS / 热点，不修改家庭路由器，不删除 WSL / Hyper-V 网卡，不替换驱动，也不关闭 Windows 防火墙。当前版本不设置开机自启。

## 本地构建与打包

在 Windows x64 上使用 Windows PowerShell：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/self-test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package.ps1 -SkipBuild
```

不需要下载 .NET SDK 或 NuGet 包。构建使用 Windows 自带的 .NET Framework C# 编译器。

- `artifacts/app/`：可运行目录。
- `artifacts/release/x2switch-版本号-windows-x64.zip`：Windows 便携发布包。
- `artifacts/release/x2switch-版本号-source.zip`：源码发布包。
- `artifacts/release/SHA256SUMS.txt`：发布包校验值。

修改图标后，运行 `scripts/generate-icon.ps1` 重新生成 `assets/app.ico` 与 `assets/app.png`。ICO 包含 16、24、32、48、64、128、256 像素尺寸。

## GitHub Release

推送 `main` 会构建、验证和打包。推送与 `version.txt` 一致的 `v版本号` 标签，会在 Windows runner 上构建并发布 GitHub Release，附带 Windows 包、源码包和校验文件。

```powershell
git tag v0.1.1
git push origin v0.1.1
```

发布包不包含开发机的用户配置、测试日志、地址或恢复备份。当前版本为便携版，未附带安装程序或代码签名。

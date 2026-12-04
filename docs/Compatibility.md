# 兼容性与验证边界

## 已验证组合

开发环境为 Windows 11 Build 26300、Clash Verge Rev 2.5.10、Mihomo v1.19.33。

| 设备 / 功能 | 结果 |
|---|---|
| MediaTek MT7925 作独立 Wi-Fi 上游 | 已验证 |
| MERCURY Wireless N Adapter 的传统热点 + ICS + TUN | 手机 TCP 与 UDP/STUN 经香港出口已验证 |
| UGREEN Wi-Fi 6 USB Adapter，AIC 6.40.60.210，传统热点 | 已验证独立 USB AP，驱动报告信道 44 / 5 GHz |
| 自定义名称、密码与手机网页访问 | 已验证 |
| 停止后恢复热点设置、密钥、Clash 模式、节点和接口绑定 | 已验证 |
| 上游有线网卡真实联网 | 尚未实测；接口选择与绑定代码已提供 |
| Switch 2 eShop、游戏下载、NAT 类型、多人联机 | 尚未实测 |
| 30 分钟稳定性及重启恢复 | 未作为本版本验收条件 |

## UGREEN 当前驱动的现代热点限制

该驱动声明 Hosted Network、Wi-Fi Direct 和 2.4 / 5 GHz 能力。但开发机上通过 Windows 原生移动热点 API 指定 USB 网卡后，实际启动的是主板的虚拟接口。

x2switch 会核实实际设备父级，发现不一致时停止并恢复，不把错误网卡上的热点显示成代理已就绪。应用按“网卡 GUID + 驱动版本 + Windows Build”在本机记住这一结果，并推荐传统模式；这些设备标识不随发布包分发。

传统模式已经在该 USB 网卡上成功运行。其频段由驱动选择；当前实际结果为 5 GHz，不代表可以强制切换到任意频段。更换硬件或驱动后需重新验证。

## 代理与游戏测试

节点的 UDP 标志只表示配置能力。实际测试应同时观察客户端请求、TUN 入站以及代理节点链；不能仅凭节点列表判断 UDP 游戏流量成功。

全局模式不强制迁移此前已建立的电脑连接。DNS、IPv6、游戏 P2P、代理出口及家庭 CGNAT 也需要独立核实。应用不会把“热点启动”或“网页可访问”当作 Switch 联机验收通过。

## 设计来源

主题参考 [ORBIT Hardware Monitor](https://github.com/Jeremy-Jia/ORBIT-Hardware-Monitor)，参考提交 `edb4bda6158aead11dcf55f0f7254f21750e7cae`。默认背景为 `#171C16`，强调色为 `#9BF00B`。x2switch 图标与网关实现独立制作，未分发 ORBIT 的硬件采集依赖。

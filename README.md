# RX 工具箱

## V1.9.8

### 两版共用

- 新增消息公告，可查看服务器按键变动提醒，点「我知道了」后同一条不再重复提醒。
- 美化管理用黄色标出待启用的包，用红色标出待禁用的包，应用前更容易核对。
- 减少挤服助手从任务栏还原时的卡顿和画面撕裂。
- 改善连续识屏时对短暂加载进度条的识别，降低重复连接的可能。
- 自定义按键与滤镜快捷键冲突时会提示，避免两个功能一起触发。
- 修复长按热键时可能连续触发的问题。
- 倒计时有多条事件同时触发时，预告和当前提醒都能看到完整列表。

## 功能

- **自动挤服助手**：支持「手动档（连续自动回车）」「单一 IP」「收藏轮询」三模式；集成 A2S UDP 服务器实时人数 / 地图探测，并利用 Windows 10/11 系统自带 OCR 后台识别进服状态后自动停止
- **屏幕外置准星**：桌面置顶全透明点击穿透窗口，内置 6 种矢量准星样式与 8 种高对比色（线宽/臂长/间隙/中心点全可调），支持导入 PNG 或剪贴板粘贴自定义准星图片
- **倒计时（时间链）**：点击穿透悬浮数字时钟，内置标准对局示例方案并支持新建/复制方案；可配置基于剩余时间触发的颜色变化、低/中/高频闪烁及描边提示标注
- **自定义快捷文本**：随手保存常用聊天或快捷文本卡片（`custom.txt`），支持关键词实时筛选（按 Esc 清空）、排序、多行编辑（Ctrl+S）及单击一键复制到剪贴板
- **主题与全局热键**：支持「护眼浅色（默认）/ 跟随系统 / 夜间深色」三档主题及全弹窗适配；提供 8 项可自定义全局热键与 `Ctrl+F10` 一键临时关闭/恢复热键
- **纯 C# 原地更新**：同目录 `.upd` 下载与 64 位 SHA256 校验、`.old` 原地改名替换与异常回滚保护，失败或只读目录时可跳转至 [GitHub Releases](https://github.com/Dauskwn/rx-tools/releases) 手动下载

## 构建

只需 Windows + 自带的 .NET Framework 4.8（`csc.exe`），**不需要**安装 .NET SDK：

```powershell
pwsh -NoProfile -File build\build.ps1
```

产物位于 `dist\Rx工具箱.exe`。

## 自检与调试

```powershell
$env:RX_SELFTEST = "1"
dist\Rx工具箱.exe        # 不建窗口运行核心单元测试，结果写 selftest.log，失败退出码 1

$env:RX_DUMP_UI = "1"
dist\Rx工具箱.exe        # 将各标签页控件坐标写入 dump-ui.log

dist\Rx工具箱.exe --dev  # 独立多实例调试启动，方便与常规实例同时运行
```

## 隐私

- 启动时默认检查版本和公告，更新源及镜像可收到请求 IP 和工具箱版本，服务端可据此统计使用量。可在「设置 → 更新与备份」关闭自动检查，手动检查和下载仍会联网。
- 启动时会查询收藏服务器。刷新、进服提醒、挤服和自动倒计时可能继续向游戏服务器、状态代理或状态站查询人数、玩家名单及回合信息。可移除收藏、停止监测或切换到手动倒计时。关闭自动更新只影响更新检查。
- 加载远程图片会访问图片所在站点。主动上传图片时，图片会交给所选图床（RX 图床或 PICUI）。持有直链的人可以查看图片，请先遮挡隐私信息。仅使用本地图片可避免这类上传。
- 提交反馈时，RX 反馈服务会收到正文、填写的联系方式和所选截图链接。截图会上传到 RX 图床。提交前可预览或取消附带环境与错误摘要，也可移除截图。请勿提交密码或密钥。
- 点击外部链接或使用浏览器查验时，目标站点会收到浏览器请求及链接所含的信息。仅查看工具箱内计算的文件摘要不会上传程序。

## Code signing policy

**Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).**

- Committers and reviewers: [@Dauskwn](https://github.com/Dauskwn) (repository owner)
- Approvers: [@Dauskwn](https://github.com/Dauskwn)
- Privacy policy: See [network activity and privacy](#隐私) for startup requests, optional services and user controls.
- Build: `.github/workflows/build.yml` compiles `src/*.cs` + `build/program.cs` with the `csc.exe`
  bundled with .NET Framework 4.8, runs `RX_SELFTEST=1` verification, then submits the artifact for signing.
- Status: signing application in progress.

## 许可

[MIT](LICENSE)。允许自由使用、修改与再分发（需保留原作者版权及许可声明）。本工具完全免费开源，官方未授权任何收费版本，请勿从付费或倒卖渠道购买。

# AniVault

<img src="src/AniVault/Resources/Icons/anivault-logo.png" alt="AniVault 标志" width="96">

[English](README.md) · **简体中文**

面向 Windows 的离线优先个人影视库，用于管理番剧、电影和剧集。采用原生 WPF（.NET 10）和 SQLite，
片库保存在本机。

![AniVault 主页，继续观看与二刷中各自成栏](docs/images/home-2.2.jpg)

## 主要功能

- 按标题、标签、观看状态、评级和播出季度浏览个人片库。
- 记录每集观看进度、收藏和备注。使用评分问卷生成个人评分，也可标记「评分待更新」。
- 主页分别展示「继续观看」和「二刷中」。作品详情里的标题和原名可以选中复制。
- 评分问卷和完整评分标准可以与主窗口并排使用。启动时会显示 AniVault 标志及加载提示。
- 可从 Bangumi、AniList、Jikan、Kitsu、TMDB 或自定义提供方查找作品，支持多选导入和可选的海报下载。
- 支持 ZIP 备份与恢复、Markdown 导出、深浅主题及中英文切换。
- 2.5.0 内置稀饭动漫 Next 和 girigiri。详情页可直接点集数查找并播放，播放器按来源分组显示可切换的线路。
- 2.6.0 可折叠在线观看列表、下载剧集离线观看。单击播放画面可暂停，播放时控制栏会在鼠标静止两秒后隐藏。
- 2.7.0 支持查找前选源、按片源提供的分辨率下载、播放器置顶和锁定。樱花动漫和风车动漫提供逐集网页入口，AGE 和巴哈姆特可在浏览器中打开。
- 2.8.0 增加独立的剧集下载窗口和右下角全屏图标。最小化主窗口时播放器继续播放。新增樱花动漫（yhdm.one）、叽哔、森之屋、番茄、海星和七色番的剧集查找。
- 2.9.0 修复切源时列表闪白，纵向显示来源与线路状态。设置里的「播放源管理」支持查看原地址、换域名、停用和恢复内置来源。
- 2.10.0 支持保存来源预设和在打开详情时自动查找剧集。播放器「换源」显示预设线路和当前可用状态。

## 下载与使用

在 [GitHub Releases](../../releases) 下载，支持 Windows 10/11 x64，无需另装 .NET。

- **便携 ZIP** `AniVault-<版本>-win-x64-portable.zip`，解压后运行 `AniVault.exe`。
- **安装程序** `AniVault-<版本>-Setup.exe`，为当前用户安装并创建开始菜单快捷方式，无需管理员权限。

首次启动时选择数据文件夹，数据库、海报、日志和备份均保存在其中。升级时先关闭 AniVault，
再一起替换程序文件。请把 `libvlc` 文件夹和 LibVLCSharp DLL 与 `AniVault.exe` 放在同一目录，
以便使用内置播放器。如果换了程序位置，在提示时选回原数据文件夹。

在线检索和海报下载默认开启，可在 **设置 → 网络 / 在线访问** 中独立关闭。
只有在使用「在线搜索」或「刷新元数据」等在线功能时，软件才会发出相应请求。

「允许在线观看」默认勾选。作品详情页可自动查找各剧集接口、切换来源，也可添加自己使用的网站。
详见 [在线观看与来源配置](docs/ONLINE_VIEWING.md#在线观看与来源配置)。

移除软件时可删除程序文件夹和安装时创建的快捷方式。在 **设置 → 数据文件夹** 中可以打开数据文件夹
和运行时缓存目录 `%TEMP%\.net\AniVault`，便于定位需要保留或清理的文件。

## 从源码构建

使用 Windows x64 和 .NET 10 SDK。

```powershell
dotnet build AniVault.slnx -c Release
dotnet test AniVault.slnx -c Release
pwsh build/publish.ps1
pwsh build/make-installer.ps1
```

打包输出位于 [dist/](dist/README.md)，安装程序需要 Inno Setup。模块约定和版本记录分别见
[架构说明](docs/ARCHITECTURE.md) 和 [实施状态](docs/STATUS.md)。

## 许可证

AniVault 采用 [MIT 许可证](LICENSE)。随包 VLC 库的许可见[播放组件声明](licenses/THIRD-PARTY-NOTICES.txt)。
截图中的作品海报归各自权利人所有。

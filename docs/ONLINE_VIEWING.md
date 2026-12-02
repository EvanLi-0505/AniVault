# Online viewing

Open any title and scroll to **Online episodes**, below the local checklist. If the library
already knows the episode count, choose an episode to look up and play it, or press
**Find episodes** to show a provider's list first. Select a source before searching or leave
**Auto match** selected to prioritize sources with in-app lines. Xifan Anime Next and girigiri
provide in-app lines. Fengche, both Sakura sources, Jibi and Fanqie list episodes and try direct
HTTPS streams advertised by the site's player. The `yhdm.one` source checks the published candidates
for availability first. Failed lines offer **Open episode in browser**. Senzhiwu, Haixing and Qisefan
provide browser links for each episode.
AGE and Bahamut provide website shortcuts. If titles are ambiguous, choose the matching title and
load its episodes. Use **Search options and manual link** to edit the query.
Use **Switch source** in the player to see the current episode's lines grouped by provider.
Each line reports its latest playback attempt. Untried lines show **Unchecked**.
Click the video to pause or resume. While playing, the controls hide after two seconds
of inactivity. Move the pointer over the player to show them again. Use the pin icon to
keep the window on top. The lock button hides the controls and leaves the unlock button visible.
The icon at bottom right toggles fullscreen. The player remains open when you minimize the main window.

## Download for offline playback

Expand **Online episodes** and open **Episode downloads**. Use **Check resolutions** to load the
quality options, then choose a local destination and start the download. Choose **Automatic /
source quality** or a resolution advertised by the sampled lines.
Episodes that lack the selected resolution are skipped. Different resolutions use separate
folders. The download window lists episodes from the most recently used download folder.
Completed episodes appear under **Downloaded episodes** and can be played with online
viewing turned off. Downloading to the same destination again reuses completed episodes.
Closing the title page or canceling preserves completed files and stops the current download.
MP4, MKV, WebM, and supported unencrypted on-demand HLS are downloadable.
External website pages, live playlists and encrypted streams require their original player.
Keep HLS episode folders intact so the local playlist can find its segments.

## Manage playback sources

Open **Settings → Playback sources**, below metadata providers, to see the original site
address, update the address, or disable a built-in source. For episode adapters, enter the
new HTTPS origin of a compatible site. The adapter keeps its existing episode routes.
Xifan and girigiri also show a separate API origin. **Restore defaults** restores both
addresses and enables the source.

Mark a source as a preset to keep it at the top of the source picker and listed in the player.
Enable automatic episode lookup separately to search that source when you open a title.
Opening the app restores local settings. If a title requires confirmation, select it in the
detail page and use **Load episodes**. Failed and timed-out sources can be edited or disabled
in Settings.

- **Muse Asia and Ani-One Asia** can search official YouTube playlists with a YouTube Data API v3
  key. Save it in **Settings → Playback sources → Custom sources and YouTube API key**.
  The key is encrypted for the current Windows user. Channel search and Bilibili Anime open in
  your browser and work without a key. Video availability depends on the provider and your region.
- Choose **Add website** to save an HTTPS website. Include `{title}` in its path or query if the
  site accepts searches by URL. It opens only when you press **Open source website**.
- Choose **Add episode API** to connect an HTTPS JSON endpoint you may use. The template must
  contain `{title}` in its path or query. AniVault sends only the title you enter in the panel.
  Use **Edit** to update an address if it changes.
- Click **Play in AniVault** for episodes with an HTTPS video stream. The player has an
  episode list and a line selector. Switching lines resumes from the current time when the
  streams have similar durations and the new stream supports seeking.
- Paste a direct HTTPS MP4, HLS (`.m3u8`), WebM or MKV URL in the panel for in-app playback.
  YouTube and other website pages use **Open in browser**. The built-in site shortcuts
  and the YouTube API provide pages rather than direct video streams.

## Episode API format

AniVault makes an explicit GET, URL encodes the search title, and reads this format.
`number` is optional. Give matching episodes the same unique number across sources to
make their playback lines selectable together. Supply `url` for a page or direct video,
or `streams` for one or more explicitly identified HTTPS video streams. Use an optional
numeric `height` for a fixed-resolution video if the feed knows its height in pixels.

```text
https://example.org/episodes?title={title}
```

```json
{
  "episodes": [
    {"number": 1, "title": "Episode one", "url": "https://example.org/watch/episode-1"},
    {
      "number": 2,
      "title": "Episode two",
      "streams": [
        {"name": "Main", "url": "https://example.org/video/episode-2.m3u8"},
        {"name": "Alternate", "url": "https://example.org/video/episode-2.mp4"}
      ]
    }
  ]
}
```

Sources are queried independently. AniVault displays up to 150 entries per source or playlist.
Switch to another source or update its saved URL if a site stops responding.

## 在线观看与来源配置

打开作品详情，下滑到本地剧集清单下面的「在线观看剧集」。已记录集数时，可以直接点一集查找并播放。
查找前可以选择来源，也可以用「自动匹配」优先选择能在软件内播放的结果。稀饭动漫 Next 和 girigiri
提供软件内播放线路。风车、两个樱花动漫来源、叽哔和番茄会尝试站点播放器公开的 HTTPS 视频直链，
其中 `yhdm.one` 会先检查候选线路的可用性。线路失败时可以打开本集网页。
森之屋、海星和七色番提供逐集网页链接。AGE 和巴哈姆特提供网站入口。
如果名字匹配不唯一，先选择正确的作品，再点「加载剧集」。
播放器右上角的「换源」按来源分组列出当前集的线路，「剧集」用于切换集数。
线路状态根据当前集的实际播放结果更新，未尝试的线路显示「未检测」。
「查找选项和手动链接」可修改搜索词或粘贴直链。

单击播放画面可暂停或继续。播放时鼠标静止两秒，画面上的控制栏和侧栏会隐藏。
移动鼠标后可以继续操作。图钉可以置顶播放器，锁定后只保留解锁按钮。
右下角图标可切换全屏。最小化主窗口时，播放器继续独立运行。
详情页的「在线观看剧集」标题可以折叠整块面板。

打开「剧集下载」，点「检测画质」后选择「自动／源画质」或检测到的分辨率，再选择保存文件夹并开始下载。
缺少指定分辨率的剧集会跳过。不同分辨率使用独立文件夹。下载窗口显示最近使用的文件夹里的离线剧集，
关闭在线观看后仍可播放。
取消或离开详情页会停止下载，已完成的剧集会保留。再次选择同一保存位置时会跳过已下载的集数。
支持 MP4、WebM、MKV 及兼容的未加密 HLS 点播。普通网页、直播和加密线路请使用原平台。
HLS 播放列表和分段文件应保留在同一个剧集目录。

「设置 → 网络 / 在线访问」里的「允许在线观看」默认勾选。关闭后会停止应用内播放，
并禁用查找和打开链接。已打开的浏览器标签页可在浏览器里关闭。

「设置 → 播放源管理」位于元数据提供方下方。可查看内置来源的原始网址、修改地址或停用来源。
使用逐集接口的内置来源可替换 HTTPS 根地址，原有搜索和播放路径保持适用。稀饭和 girigiri 也可以单独修改 API 地址。
点「恢复默认」可还原原始地址并重新启用来源。
勾选「启动后使用此来源预设」后，来源会优先显示在详情页选择框，也会列在播放器的换源列表中。
再勾选自动查找，可在打开详情时加载能唯一匹配的剧集。作品有歧义时，请在详情页确认并加载剧集。
某个来源超时后可以继续尝试其他来源，也可以在设置中修改地址或停用。

- 哔哩哔哩番剧和 YouTube 频道可在浏览器打开。Muse Asia 和 Ani-One Asia 的应用内查询
  需要在设置中填写 YouTube Data API v3 密钥。可观看的内容受平台和地区限制。
- 「添加网站」可保存 HTTPS 页面。若网站支持 URL 搜索，可用 `{title}` 代替作品名。
- 「添加剧集接口」使用上面的 JSON 格式。网站域名或接口变化后，可在设置里选择来源并修改。
  不同来源为同一集返回相同且唯一的 `number` 时，播放器会合并该集的可选线路。
- HTTPS MP4、HLS（`.m3u8`）、WebM 和 MKV 直链可在软件内打开。播放器支持选集和手动换源。
  两条线路时长接近且新线路可以跳转时，切换后从原来的进度继续播放。
- YouTube 和普通网页来源使用默认浏览器。在线观看列表与本地观看清单独立，
  观看后可以按自己的习惯手动勾选集数。

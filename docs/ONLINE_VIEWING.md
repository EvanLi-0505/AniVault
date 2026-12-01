# Online viewing

Open any title and scroll to **Online episodes**, below the local checklist. Edit the search
title if needed, then choose **Find across sources**. The panel selects the first source that
returns an episode list. Switch the source from the drop-down to compare alternatives.
A source can show a list of candidate playlists. Pick the correct season or language, then use
**Load videos**. The videos retain the list and titles provided by the source, which can include extras.

- **Muse Asia and Ani-One Asia** can search official YouTube playlists with a YouTube Data API v3
  key. Save it in **Settings → Network / online access → Viewing sources and YouTube API key**.
  The key is encrypted for the current Windows user. Channel search and Bilibili Anime open in
  your browser and work without a key. Video availability depends on the provider and your region.
- Choose **Add website** to save an HTTPS website. Include `{title}` in its path or query if the
  site accepts searches by URL. It opens only when you press **Open source website**.
- Choose **Add episode API** to connect an HTTPS JSON endpoint you may use. The template must
  contain `{title}` in its path or query. AniVault sends only the title you enter in the panel.
  Use **Edit** to update an address if it changes.
- Use **Open in browser** to play a site page or an HTTPS video link. You can paste a link
  directly in the panel.

## Episode API format

AniVault makes an explicit GET, URL encodes the search title, and reads this format.
`number` is optional. Use accessible HTTPS episode pages or direct MP4 links.

```text
https://example.org/episodes?title={title}
```

```json
{
  "episodes": [
    {"number": 1, "title": "Episode one", "url": "https://example.org/watch/episode-1"},
    {"number": 2, "title": "Episode two", "url": "https://example.org/video/episode-2.mp4"}
  ]
}
```

Sources are queried independently. AniVault displays up to 150 entries per source or playlist.
Switch to another source or update its saved URL if a site stops responding.

## 在线观看与来源配置

打开作品详情，下滑到本地剧集清单下面的「在线观看剧集」。点击「查找各来源」后，
AniVault 优先选择能返回剧集的来源，也可以用下拉框切换。遇到名称相近的播放列表时，
请选定正确的季度或语言版本，再点「加载剧集」。

「设置 → 网络 / 在线访问」里的「允许在线观看」默认勾选。关闭后，AniVault 会停止发起新的查找和打开链接。
浏览器标签页可在浏览器里关闭。

- 哔哩哔哩番剧和 YouTube 频道可在浏览器打开。Muse Asia 和 Ani-One Asia 的应用内查询
  需要在设置中填写 YouTube Data API v3 密钥。可观看的内容受平台和地区限制。
- 「添加网站」可保存 HTTPS 页面。若网站支持 URL 搜索，可用 `{title}` 代替作品名。
- 「添加剧集接口」使用上面的 JSON 格式。网站域名或接口变化后，可在设置里选择来源并修改。
- 播放页和 HTTPS 视频链接在默认浏览器中打开。在线观看和本地剧集清单是独立的，
  观看后可以按自己的习惯手动勾选集数。

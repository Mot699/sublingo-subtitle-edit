# SubLingo Translate for Subtitle Edit

A plugin for [Subtitle Edit 5](https://github.com/SubtitleEdit/subtitleedit) that translates subtitle lines with [sublingo.cc](https://sublingo.cc/?ref=subtitle-edit), an online AI translator for subtitles.

- **No API key and no account.** 2,000 lines a day are free, within a daily total shared by all users of the plugin. More needs a paid credit pack.
- **Context.** Lines are sent in blocks of 30, so the translator sees the dialogue around each line.
- **Glossary.** Names and terms keep the same translation in every episode. Up to 20 entries, or 200 with a credit key.
- **Only the text changes.** Timing and styles are never touched, formatting tags are normally kept, and it is one undo step.
- **One language or both.** Replace the text, or keep the original above or below the translation.
- **Batch convert.** Translate a whole season from **Tools → Batch convert → Run plugin**.

![The plugin window: language, lines, result, names and terms, credit key](docs/window.png)

Subtitle Edit already has many built-in translation engines. This plugin is for people who don't want to set up an API key and do want a glossary.

## Install

Needs Subtitle Edit 5.4 or newer on Windows, Linux or macOS.

1. Download the zip for your system from [Releases](../../releases) and unpack it into the `Plugins` folder in the Subtitle Edit data folder.
2. Turn on the menu: **Options → Settings → Appearance → Show Plugins menu**.
3. Restart Subtitle Edit.

On macOS, a zip downloaded with a browser may be blocked the first time. In that case run `xattr -dr com.apple.quarantine` on the unpacked `SubLingo` folder.

## Use

1. Open a subtitle and choose **Plugins → SubLingo Translate**. If lines are selected, Subtitle Edit asks whether to use those or all lines.
2. Pick the language. With a selection you can also go on from the first selected line to the end.
3. Click **Translate**.

If you stop, or the free lines run out halfway, you choose what happens to the lines that are done:

- **Continue** translates the rest, for example after pasting a credit key.
- **Keep** puts them in the subtitle. The window and the status bar name the lines that are still missing, so you can select those and run the plugin again. If Subtitle Edit no longer asks which lines to use, set it back to ask in **Manage plugins** first, or it may send all lines again.
- **Discard** drops them. The lines still count as used.

Free lines reset at 00:00 UTC.

In Batch convert, click **Configure** once to choose the language. A file that can't be translated completely is reported as failed instead of being saved half done. Run the batch again later and it goes on from there: finished lines are remembered for 7 days and not counted twice.

This also means that the same file with the same language and glossary gives the same translation for 7 days. To translate it anew, delete the `finished` folder in `Plugins/Data/SubLingo Translate`.

## Free lines and price

- 2,000 lines a day for each internet connection, shared with the sublingo.cc website.
- All users of this plugin also share a daily total of 10,000 free lines. If it is used up, the website still works.
- A pack of 10,000 lines costs $5 at [sublingo.cc/credits](https://sublingo.cc/credits?ref=subtitle-edit). It is a one-time payment, not a subscription, and it uses a larger AI model.

## Privacy

The plugin sends these to `https://sublingo.cc/api/translate`: the text of the lines you translate with their formatting tags, the target language, your glossary, and your credit key if you entered one. The first request of a job also says how many lines it has and the subtitle format. The file name, timing, styles and video are not sent. SubLingo passes the text on to an AI model hosted by Replicate. See the [privacy policy](https://sublingo.cc/privacy).

Subtitle Edit saves your choices, including the credit key, in its own settings file on your computer. Batch convert also keeps finished translations for 7 days in the plugin's data folder on your computer.

## Build

Needs the .NET 10 SDK.

```
dotnet test tests/SubLingo.Tests.csproj
dotnet publish SubLingo.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o staging/SubLingo
```

Copy `plugin.json` next to the program. `python tests/e2e.py <program>` runs it the way Subtitle Edit does.

## Who makes this

The people who run sublingo.cc. It is not part of the Subtitle Edit project. Problems and ideas: [open an issue](../../issues).

MIT license.

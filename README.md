# BeatSaberJapaneseFontFix

Beat Saber の日本語表示で、フォント混在による文字サイズのばらつきを軽減する独立 Mod です。

- 日本語のかな・漢字に Windows の游ゴシック UI を優先します。
- フォントを変更しても、元の日本語表示の行間を維持します。
- 未収録文字は従来のフォールバックフォントで表示し、対応する環境では日本語文字の有効スケールを 0.8 に揃えます。安全にサイズを揃えられないフォールバックフォントはそのまま表示します。
- 既存の英数字やゲーム固有の記号は維持します。
- OS のフォントを利用し、フォントファイルは同梱しません。

## 関連 Mod

[SongRowFix](SongRowFix/) は、曲一覧の曲名が重なったり表示されなくなったりする問題を修正する独立 Mod です。日本語フォントの変更はこのページの BeatSaberJapaneseFontFix を、曲一覧の修正は SongRowFix の [導入方法](SongRowFix/#導入) を参照してください。必要に応じて両方を導入できます。

## 導入

| Beat Saber（Windows PC） | 必要なBSIPA | 同梱Harmony | 使用ZIP |
| --- | --- | --- | --- |
| 1.29.1 | [4.3.6+1.29.1](https://beatmods.com/mods/1) | 2.10.2 | BS1.29.1（alpha.4） |
| 1.30.2、1.31.0、1.31.1、1.32.0、1.33.0、1.34.0、1.34.2、1.34.5、1.34.6、1.35.0、1.36.0、1.36.2、1.37.0、1.37.1 | [4.3.6](https://beatmods.com/mods/1) | 2.10.2 | Adaptive（alpha.4） |
| 1.37.2～1.37.5、1.38.0、1.39.0、1.39.1、1.40.0～1.40.8 | [4.3.6](https://beatmods.com/mods/1) | 2.10.2 | Adaptive（alpha.4） |
| 1.41.1、1.42.0～1.42.3、1.43.0、1.44.0～1.44.3、1.45.0 | [4.3.8](https://beatmods.com/mods/1) | 2.16.1 | Adaptive（alpha.4） |
| 1.45.1～1.45.3、1.46.0、1.47.0 | [4.3.8](https://beatmods.com/mods/1) | 2.16.1 | Adaptive（alpha.4） |

バージョンの選択はBeatModsのBSIPA対応表に従います。HarmonyはBSIPAに含まれるため別途導入不要です。その他の必須Modはありません。Adaptiveは上記のゲーム版で共通のZIPを使用します。

1. 使用中のゲーム版に対応するBSIPAを導入します。
2. [Releases](https://github.com/hosinohito/BeatSaberJapaneseFontFix/releases) から、名前が `BeatSaberJapaneseFontFix-` で始まる表にあるZIPを1つ取得します。
3. ゲーム終了中にBeat Saberフォルダーへ展開し、起動します。設定は不要です。

削除するにはゲーム終了中に Plugins/BeatSaberJapaneseFontFix.dll を削除します。

## 開発者向け

.NET Framework 4.7.2 を対象にします。ゲームDLLやフォントはソース配布に含めません。

- latest/: Adaptive共通版。TextMeshPro のフォント生成・字形追加・解決処理と Harmony を実行時に選択します。Unity 2019 / 2022 / 6 のAPI形状とBSIPA依存版に合わせています。
- src/: 1.29.1専用版。対象ゲームのTextMeshProとHarmonyを直接参照します。
- tests/: 共通行メトリクスのCPU回帰と、1.29.1向け Unity 2019 独立プローブ（3D / UGUI、複数行、混在、行間・リッチテキスト）。

Build.ps1 の -Target Latest（Adaptive）または -Target Legacy を指定します。

引数:
- Dotnet: .NET SDK の dotnet.exe
- IPAReferencePath: 対象の IPA.Loader.dll。Adaptiveの配布用にはBSIPA 4.3.6を使用。
- UnityModuleDir: Unity Editor の Data/Managed/UnityEngine。Adaptiveの配布用にはUnity 2019.4を使用。
- FrameworkRoot: .NET Framework 4.7.2 reference assemblies パッケージの build ディレクトリ
- GameRefDir: Legacy の場合、Unity.TextMeshPro.dll、UnityEngine.UI.dll、0Harmony.dll を置いた参照ディレクトリ

出力は dist/Latest または dist/Legacy です。

# BeatSaberJapaneseFontFix

Beat Saber の日本語表示で、フォント混在による文字サイズのばらつきを軽減する独立 Mod です。

- 日本語のかな・漢字に Windows の游ゴシック UI を優先します。
- 未収録文字は従来のフォールバックフォントで表示し、日本語文字の有効スケールを 0.8 に揃えます。
- 既存の英数字やゲーム固有の記号は維持します。
- OS のフォントを利用し、フォントファイルは同梱しません。

## 導入

Windows PC 版 Beat Saber のバージョンに合う ZIP を Releases から取得し、ゲーム終了中にインストールフォルダーへ展開してください。

| Beat Saber | BSIPA | 配布版 |
| --- | --- | --- |
| 1.29.1 | 4.3.6 | 0.1.0-alpha.1 |
| 1.47.0 | 4.3.8 | 0.1.0-alpha.2 |

二つの配布版を同時に入れないでください。削除するにはゲーム終了中に Plugins/BeatSaberJapaneseFontFix.dll を削除します。

## 開発者向け

.NET Framework 4.7.2 を対象とします。対象ゲームの BSIPA、対応 Unity の Managed/UnityEngine モジュールを参照します。ゲーム DLL やフォントは含めません。

- latest/: 1.47.0 用。TextMeshPro のランタイム API と Harmony のパッチを使用。
- src/: 1.29.1 用。TextMeshPro と Harmony を直接参照。
- tests/: 1.29.1 用 Unity 2019 独立プローブ。

Build.ps1 の -Target Latest または -Target Legacy を指定してビルドします。

引数:
- Dotnet: .NET SDK の dotnet.exe
- IPAReferencePath: 対象ゲームの IPA.Loader.dll
- UnityModuleDir: 対応 Unity Editor の Data/Managed/UnityEngine
- FrameworkRoot: .NET Framework 4.7.2 reference assemblies パッケージの build ディレクトリ
- GameRefDir: Legacy の場合、Unity.TextMeshPro.dll、UnityEngine.UI.dll、0Harmony.dll を置いた参照ディレクトリ

出力は dist/Latest または dist/Legacy です。

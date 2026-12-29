# SongRowFix

曲一覧の曲名が別の曲名と重なったり、表示されなくなったりするのを治す Mod です。フォントを追加する必要はありません。BeatSaberJapaneseFontFix とは独立して使えます。

## 導入

| Beat Saber（Windows PC） | 必要な BSIPA | 同梱 Harmony | 使用 ZIP |
| --- | --- | --- | --- |
| 1.29.1 | 4.3.6+1.29.1 | 2.10.2 | BS1.29.1 |
| 1.30.2、1.31.0、1.31.1、1.32.0、1.33.0、1.34.0、1.34.2、1.34.5、1.34.6、1.35.0、1.36.0、1.36.2、1.37.0、1.37.1 | 4.3.6 | 2.10.2 | Adaptive |
| 1.37.2～1.37.5、1.38.0、1.39.0、1.39.1、1.40.0～1.40.8 | 4.3.6 | 2.10.2 | Adaptive |
| 1.41.1、1.42.0 | 4.3.8 | 2.16.1 | Adaptive |
| 1.42.1 以降（動作未確認） | ゲーム版対応の BSIPA（1.47.0 までは 4.3.8） | BSIPA 同梱（4.3.8 は 2.16.1） | Adaptive |

[BeatMods の BSIPA](https://beatmods.com/mods/1) を使用してください。Harmony は BSIPA に含まれます。他の必須 Mod はありません。

1. 使用中のゲーム版に対応する BSIPA を入れます。
2. [SongRowFix のリリース](https://github.com/hosinohito/BeatSaberJapaneseFontFix/releases/tag/v0.1.0-alpha.4) から、名前が `SongRowFix-` で始まる表にある ZIP を1つ取得します。
3. ゲーム終了中に、試作版の DotSongRowFix.dll が Plugins フォルダーにある場合は削除します。新旧を同時に入れないでください。
4. ZIP を Beat Saber フォルダーに展開し、ゲームを起動します。設定は不要です。

削除するにはゲーム終了中に Plugins/SongRowFix.dll を削除します。

1.29.1 は実ゲームで元の修正を確認しています。Adaptive は表に挙げた各ゲーム版の参照 API を確認しています。1.42.1 以降もゲーム側の対応 API が変わっていなければ、そのまま動く可能性があります。動作未確認ですが、試す場合は **Adaptive 版** と使用中のゲーム版に対応する BSIPA を導入してください。Adaptive は起動時に必要な API を確認し、異なる場合は曲一覧に変更を加えず、その旨をログに出します。

## 開発者向け

.NET Framework 4.7.2。ゲームDLL、フォント、Harmony、BSIPAそのものは同梱しません。
- src/: 製品ソースと2種類の埋込manifest
- tests/: API・文字判定の合成回帰、隔離Unity実TMPプローブ
- tools/: ビルド、プローブ実行
- [互換性と検証の範囲](COMPATIBILITY.md)

tools/Build.ps1 に -Dotnet、-IPAReferencePath、-FrameworkRoot、-Target Legacy または Adaptive を指定します。ZIP のデフォルト出力は親プロジェクトの .local/SONGROW-RELEASE-001/<Target>/package/ です。-Output で空の出力先を指定できます。tests/Run-ApiChecks.ps1 にはそれぞれのビルドDLL、IPA参照、TempDirを指定します。tools/Run-UnityProbe.ps1 は実ゲーム1.29.1 TMP DLLを参照した隔離Unity試験です。

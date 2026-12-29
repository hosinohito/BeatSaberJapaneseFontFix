# 互換性・検証範囲

Beat Saber 1.29.1 の実ゲームにて、曲一覧のTextMeshPro生成が非空タイトルに対して0文字で終了し、以前の頂点が残る症状を確認。同じ行だけ修復する独立実装を実機で確認済み。公開版では名前をSongRowFixに変更し、AdaptiveのAPI選択を追加した。

ゲーム参照の署名は [beat-forge/beatsaber-stripped](https://github.com/beat-forge/beatsaber-stripped) の実行不能な参照アセンブリを、公開版の枝ごとにメモリ上で読み取り比較した。1.29.1 実ゲームの確認と、1.30.2～1.42.0 の32版の参照署名は区別する。

| 範囲 | 曲一覧のデータ設定 | TMP 再生成 |
|---|---|---|
| 1.29.1 | IPreviewBeatmapLevel, bool×3 | SetText(string), ForceMeshUpdate(), m_TextParsingBuffer |
| 1.30.2～1.34.2（対応表掲載版） | IPreviewBeatmapLevel, bool×3 | SetText(string,bool), ForceMeshUpdate(bool,bool), m_TextProcessingArray/UnicodeChar |
| 1.34.5～1.37.3（対応表掲載版） | BeatmapLevel, bool×3 | 同上 |
| 1.37.4～1.40.8（対応表掲載版） | BeatmapLevel, bool×4 | 同上 |
| 1.41.1、1.42.0 | BeatmapLevel, bool×4 | 同じ近代API、m_TextProcessingArray/TextProcessingElement |

Adaptive は両方のBeatmapLevel型とbool3～4個の署名、TMPの2引数再生成APIと解析バッファ要素、必要なレイアウトプロパティ等を確認した場合のみpatchを実行する。未知の形状では何も変更しない。追加互換性の責務を既存Font Modから分離した。

実BSIPA 4.3.6 reference（Legacy/Adaptive）および4.3.8 reference（Adaptive確認ビルド）でwarning0/error0。Adaptiveの両参照ビルドは76 method ILと162 memberref署名が全一致。IPA.Loaderのassembly identityは2.0.0.0です。HarmonyとTMPは実行時の既存ゲーム環境のものを使用する。

公開候補の合成回帰32assert PASS。Legacy/Adaptiveそれぞれ対応するAPIと未対応API拒否、3種類の曲一覧データ設定署名、曖昧・無関係署名拒否、再解析の引数、欠落グリフの元位置対応、古い曲名拒否、manifestと追加参照なしを確認。ZIPを読取し、内訳がPlugins/SongRowFix.dll1件、DLLのSHA256一致を確認。既存実機確認済みの修正元版で実TMPの合成回帰50assert、特殊文字既定代替表示・4件の旧症状回復・正常行非変更・セル再利用設定復元を確認。Adaptive各ゲーム版の実動作実証ではなく署名確認である点に注意。

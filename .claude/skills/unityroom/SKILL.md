---
name: unityroom
description: metro の unityroom 版 (WebGL) を CLI でビルドしてブラウザで確認する。「unityroom 版を作って」「Unity Room を更新」「WebGL ビルドして」と言われたときに使う。
---

# unityroom 版を作る

開発は Windows 版のまま行い、更新したいときだけこの手順を使う。アップロードはユーザーが自分で行う。

## 手順

1. **状態確認**: `git status --short` を控える (手順 4 で、ビルドが変えたファイルと区別するため)。
2. **エディタを閉じる**: `unity status` で開いていれば、Play 中でないことと未保存のシーンがないことを確かめる。あれば止めてユーザーに聞く。
   ```powershell
   unity command --project-path . "script eval" --code "UnityEditor.EditorApplication.delayCall += () => UnityEditor.EditorApplication.Exit(0); return 0;"
   ```
3. **ビルド** (10 分以上かかるのでバックグラウンドで実行):
   ```powershell
   unity build . --target WebGL --execute-method WebBuild.Build --no-tail
   ```
   ログ (`Logs/build-WebGL-*.log`) の `WebBuild: Succeeded` を確認する。出力は `Builds/unityroom/`。終了時にビルドターゲットは Windows に戻る。
4. **後片付け**: ビルドが勝手に書き換えるファイル (`Assets/Settings/*_RPAsset.asset`、`ProjectSettings/UnityConnectSettings.asset`、`Assets/UI/MetroSign/Fonts`) は `git checkout` で戻す。**手順 1 の時点で変更があったファイルは戻さない。**
5. **確認**: preview_start `unityroom-build` (`.claude/launch.json`) で開き、タイトル → 曲選択 → プレイ → リザルトで、日本語と HUD の表示、コンソールのエラーを見る。画面は 16:9 で確認する。
6. **エディタを開き直す**: `unity open .`。
7. **アップロードの案内**: unityroom の投稿画面で `Builds/unityroom/Build/` の 4 ファイル (`unityroom.loader.js`、`unityroom.framework.js.gz`、`unityroom.data.gz`、`unityroom.wasm.gz`) を上げ、Unity のバージョンを選び、画面サイズは 16:9 にする。

## 注意

- 曲と表紙画像はすべてビルドに入る。曲を追加したときは、公開してよいかをユーザーに確認する。
- 音のずれとゲームパッドは自動では確かめられない。ユーザーに実機で確認してもらう。

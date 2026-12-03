# SpaceCasino 体験版

UnityとC#で個人開発した3Dゲーム『SpaceCasino』のポートフォリオ向け体験版です。カジノで獲得したチップを使って施設を建て、惑星を育てます。

## Windows（64ビット）で遊ぶ

1. [GitHub Releases](https://github.com/Konb1n1Ten1n/SpaceCasino-Demo/releases/latest)の「Assets」から `SpaceCasino-Demo-Windows-x64.zip` をダウンロードします。
2. ZIPの中身をすべて展開し、展開先の `SpaceCasino.exe` を起動します。

オフラインのシングルプレイ用です。セーブ先はSteamで配布している体験版と分けています。GitHubで配布するWindows版には、ゲーム内ラジオの曲を含め元の効果音とBGMを収録しています。

公開Unityプロジェクトは再配布可能な差し替え音源を使っています。

## Unityで開く

Gitをインストールし、コマンドラインで `git` を実行できるようにします。リポジトリをクローンしたら `Assets` と `ProjectSettings` があるフォルダーをUnity Hubに追加し、Unity Editor `6000.3.26f1` で開きます。初回はパッケージの取得にインターネット接続が必要です。

パッケージの取得とインポートが終わったら、Projectウィンドウで `HomeScene`（`Assets/Scenes/HomeScene.unity`）を開いてPlayボタンを押します。

## 主な実装・制作内容

- 施設の配置機能と惑星が段階的に緑化する処理
- ブラックジャックやルーレットなどのカジノゲーム
- UI、カメラ、セーブデータの実装
- 一部の3Dモデル、VFX、シェーダーの制作

公開にあたり光の演出を作り直し、背景素材の一部も差し替えました。[第三者素材の表記](Assets/StreamingAssets/ThirdPartyNotices/)

[Steamの体験版](https://store.steampowered.com/app/4966680/?l=japanese)
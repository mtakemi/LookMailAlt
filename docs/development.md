# ビルドとテスト

技術: C# / .NET 10 WinForms, [MailKit](https://github.com/jstedfast/MailKit) 4.18

## ビルド (Docker)

```powershell
docker compose up -d
docker compose exec -T sdk sh /work/build.sh
```

`dist\LookMailAlt.exe` (単一ファイル、約 9MB、ランタイム非同梱) が出力される。

- .NET のセキュリティ修正はランタイムの更新で反映される (再ビルド不要。同じ 10.0.x の最新パッチ版が自動で使われる)。
  Windows Update の「その他の Microsoft 製品の更新プログラムを受け取る」をオンにするか、`winget upgrade Microsoft.DotNet.DesktopRuntime.10` で更新する。
- MailKit / MimeKit の修正は exe に含まれるので、パッケージのバージョンを上げて再ビルドする。

## テスト (Docker)

```powershell
docker compose exec -T sdk sh /work/test.sh
```

GUI 以外の部分 (フィルタ、ヘッダ解析、HTML のテキスト化、設定の保存形式、LookMail.ini の取り込み、POP3 のチェック / 本文取得) を xUnit でテストする。
POP3 はテスト用の POP3 サーバを立てて、サーバのメールを変更するコマンド (DELE) や定期チェックでの本文取得 (RETR) を送らないことも確かめる。

## リリース (GitHub Actions)

`v` で始まるタグを push すると `.github/workflows/release.yml` が動き、
テスト → ビルド (タグのバージョンを exe に設定) → `LookMailAlt-<版>-win-x64.zip` と `SHA256SUMS.txt` を作成 → GitHub Release を**下書き**で作成する。

1. `src/LookMailAlt/LookMailAlt.csproj` の `<Version>` を新しいバージョンにして commit / push する
   (タグの `1.2.3` 部分と一致しないとワークフローが止まる。ローカルでビルドした exe も同じバージョンになる)。
2. タグを push する。

```powershell
git tag v1.0.0
```

```powershell
git push origin v1.0.0
```

3. Releases 画面で下書きを確認してから「Publish release」で公開する。

- `v1.1.0-beta.1` のように `-` を含むタグはプレリリースになる (csproj は `1.1.0` のまま。About には `1.1.0-beta.1` と出る)。
- zip の中身: `LookMailAlt.exe`、`README.md`、`README.ja.md`、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`docs/`。
- ビルドはローカルと同じ `compose.yaml` の sdk コンテナで行う。
- `.gitattributes` で `*.sh` を LF に固定している (CRLF になるとコンテナの `sh` で動かない)。

## アイコンの再生成

```powershell
docker run --rm -v "${PWD}:/work" -w /work python:3.12-slim sh -c "pip install -q pillow && python tools/make_icon.py"
```

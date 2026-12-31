# LookMailAlt

日本語 | [English](README.en.md)

LookMail (v1.2.4 / 2005年, power 氏作) という洗練されたデザインの素晴らしいメールチェッカーがあります。
LookMail を使える環境では、LookMail を使うことをおすすめします。

私の環境では Windows 11 に移行したところ LookMail が正常に動作しなくなったため、
LookMail の代替 (Alternative) として作成しました。[^1]

<p align="center">
  <img src="docs/images/demo.gif" width="800" alt="動作の様子: メール一覧 (新着は太字、フィルタで色付けした行、添付マーク)、ツールチップ、ダブルクリックでプレビュー">
</p>

## 特徴

- LookMail と同じシンプルな一覧で、新着をフォーカスを奪わずにポップアップ表示
- IMAP (新規アカウントの既定) / POP3 / APOP、SSL/TLS・STARTTLS に対応。Outlook.com / Microsoft 365 は Microsoft、Gmail は Google のサインイン (OAuth2) も使える ([Gmail の設定手順](docs/gmail-oauth.md))
- サーバ上のメールは変更・削除しない (一覧からの削除はローカルのみ)
- LookMail.ini からアカウント・色・フィルタを取り込める (パスワードは再入力)
- 画面の言語は日本語 / English を選べる

## スクリーンショット

| プレビュー | 設定 (メッセージ一覧) |
|---|---|
| <img src="docs/images/preview.png" alt="メールをダブルクリックすると一覧の下にプレビューを表示"> | <img src="docs/images/settings-3-list.png" alt="設定画面: 表示ディスプレイ・表示位置・表示方法など"> |
| メールをダブルクリック (または Enter) すると、一覧の下にプレビューを表示 | 表示ディスプレイ・表示位置・表示方法 (スライド / ロール / フェイド) など |

画面はダミーのメールで撮影したものです。他の設定画面は [機能とキー操作](docs/features.md#設定画面) を参照。

## 動作環境

- Windows 11 (x64)
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)。`winget install Microsoft.DotNet.DesktopRuntime.10` でも入る

動作確認は次の環境でのみ行っています。それ以外の環境・メールサーバでの動作は確認していません。

- OS: Windows 11 Home (x64)
- メールサーバ: Gmail、Dovecot

## 免責事項

本ソフトウェアは無保証です。本ソフトウェアの使用によって生じたいかなる損害 (データの損失、メールの見落とし、不具合による障害などを含む) についても、作者は一切の責任を負いません。
ご利用は自己責任でお願いします。

## ライセンス

[MIT License](LICENSE)

exe に含まれるライブラリ (MailKit / MimeKit など、いずれも MIT License) は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照。

## ドキュメント

- [機能とキー操作](docs/features.md) (起動オプション、設定ファイルの場所を含む)
- [LookMail の Windows 11 での表示不具合への対策](docs/windows11.md)
- [ビルドとテスト](docs/development.md)

## 更新履歴

### v1.0.3 (2026-12-29)

- Gmail で Google のサインイン (OAuth2) に対応。アプリ パスワードも引き続き使える ([設定手順](docs/gmail-oauth.md))
- フィルタの正規表現の判定が時間切れになった時、「ない時」のフィルタで必要なメールまで隠れることがあったのを修正
- POP3 サーバの応答が不完全な時に、一覧からメールが消えることがあったのを修正
- 削除したアカウントのメールが一覧に残るのを修正
- 「エディタで表示」で、件名が同じ別のメールの一時ファイルを上書きすることがあったのを修正

### v1.0.2 (2026-12-01)

- POP3 で、一覧に添付マークが付かなかったのを修正

### v1.0.1 (2026-11-30)

- Outlook.com / Microsoft 365 で Microsoft のサインイン (OAuth2) に対応
- アカウント設定で、メールサービスを一覧から選べるようにした
- 新規アカウントの既定を IMAP に変更
- 「証明書エラーを無視する」を、手動設定のパスワード認証だけで使えるように制限

### v1.0.0 (2026-11-26)

- 最初のリリース

---

[^1]: LookMail の作者に問い合わせを試みましたが、メールサーバーから「550 RCPT TO: User unknown」という応答があり、連絡が取れませんでした。

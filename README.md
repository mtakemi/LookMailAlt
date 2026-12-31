# LookMailAlt

English | [日本語](README.ja.md)

There is a wonderful mail checker with a refined design called LookMail (v1.2.4, 2005, by power).
If LookMail works in your environment, I recommend using LookMail.

In my environment, LookMail stopped working properly after I moved to Windows 11,
so I created this as an alternative to it.[^1]

<p align="center">
  <img src="docs/images/demo.gif" width="800" alt="Demo: the mail list (new mail in bold, rows colored by filters, attachment marks), tooltips, and the preview opened by double-clicking">
</p>

## Features

- The same simple list as LookMail, popping up on new mail without stealing focus
- Supports IMAP (the default for new accounts) / POP3 / APOP, with SSL/TLS and STARTTLS. You can also sign in (OAuth2) with Microsoft for Outlook.com / Microsoft 365, and with Google for Gmail ([Gmail setup guide](docs/gmail-oauth.md), in Japanese)
- Never modifies or deletes mail on the server (deleting from the list is local only)
- Can import accounts, colors, and filters from LookMail.ini (passwords must be re-entered)
- The user interface is available in Japanese and English

To switch the interface to English, right-click the tray icon, open the settings (「設定」), choose English under 「言語 / Language」 on the last tab (「その他」), and restart the app when prompted.

## Screenshots

| Preview | Settings (Message list) |
|---|---|
| <img src="docs/images/preview.png" alt="Double-clicking a message shows its preview below the list"> | <img src="docs/images/settings-3-list.png" alt="Settings window: display, position, animation, and more"> |
| Double-click a message (or press Enter) to show its preview below the list | Display, position, animation (slide / roll / fade), and more |

The screenshots show the Japanese interface with dummy messages. For the other settings tabs, see [Features and keyboard shortcuts](docs/features.md#設定画面) (in Japanese).

## Requirements

- Windows 11 (x64)
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64). You can also install it with `winget install Microsoft.DotNet.DesktopRuntime.10`

The app has been tested only in the following environment. Other environments and mail servers have not been tested.

- OS: Windows 11 Home (x64)
- Mail servers: Gmail, Dovecot

## Disclaimer

This software comes with no warranty. The author accepts no liability for any damage arising from its use (including data loss, missed mail, and failures caused by defects).
Use it at your own risk.

## License

[MIT License](LICENSE)

For the libraries included in the exe (MailKit, MimeKit, and others, all under the MIT License), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Documentation

The following documents are in Japanese.

- [Features and keyboard shortcuts](docs/features.md) (including command-line options and the location of the settings files)
- [How the LookMail display problems on Windows 11 are avoided](docs/windows11.md)
- [Building and testing](docs/development.md)

## Changelog

### v1.0.3 (2026-12-29)

- Added Google sign-in (OAuth2) for Gmail. App passwords still work ([setup guide](docs/gmail-oauth.md), in Japanese)
- Fixed an issue where "Does not contain" filters could hide mail you need when regular expression matching timed out
- Fixed an issue where mail could disappear from the list when a POP3 server returned an incomplete response
- Fixed mail from deleted accounts remaining in the list
- Fixed an issue where opening a message in the editor could overwrite the temporary file of another message with the same subject

### v1.0.2 (2026-12-01)

- Fixed attachment marks not appearing in the list with POP3

### v1.0.1 (2026-11-30)

- Added Microsoft sign-in (OAuth2) for Outlook.com / Microsoft 365
- Mail services can now be chosen from a list in the account settings
- Changed the default for new accounts to IMAP
- Restricted "Ignore certificate errors" to manually configured accounts with password authentication

### v1.0.0 (2026-11-26)

- Initial release

---

[^1]: I tried to contact the author of LookMail, but the mail server responded with "550 RCPT TO: User unknown", so I was unable to reach them.

# Third-party notices

`LookMailAlt.exe` には次のライブラリが含まれています。いずれも MIT License です。

| ライブラリ | バージョン | 著作権表示 | ライセンス |
|---|---|---|---|
| [MailKit](https://github.com/jstedfast/MailKit) | 4.18.2 | .NET Foundation and Contributors | MIT |
| [MimeKit](https://github.com/jstedfast/MimeKit) | 4.18.2 | .NET Foundation and Contributors | MIT |
| [BouncyCastle.Cryptography](https://github.com/bcgit/bc-csharp) | 2.7.0 | Copyright © Legion of the Bouncy Castle Inc. 2000-2026 | MIT |
| [Microsoft.Identity.Client (MSAL.NET)](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) | 4.92.0 | © Microsoft Corporation. All rights reserved. | MIT |
| [Microsoft.IdentityModel.Abstractions](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) | 8.14.0 | © Microsoft Corporation. All rights reserved. | MIT |
| [.NET](https://github.com/dotnet/runtime) apphost (exe の起動部分、Microsoft.NETCore.App.Host.win-x64) | 10.0.15 | © Microsoft Corporation. All rights reserved. / Copyright (c) .NET Foundation and Contributors | MIT |

[System.Security.Cryptography.ProtectedData](https://github.com/dotnet/runtime) (パスワードの暗号化 DPAPI、MIT) は .NET 10 Desktop Runtime に含まれるものを使うため、exe には含まれていません。

## MIT License (上記ライブラリ共通の本文)

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

.NET ランタイム本体は exe に含まれていません (別途インストールする .NET 10 Desktop Runtime を使います)。

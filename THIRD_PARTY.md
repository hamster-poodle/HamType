# HamType — ライセンス

HamType本体は [MIT License](LICENSE) です。以下のパスは配布ZIPの `HamType/app/` を基準にしています。

| 同梱物 | ライセンスと第三者表示 |
| --- | --- |
| [mmBERT-small](https://huggingface.co/jhu-clsp/mmBERT-small)（[MIT](https://github.com/JHU-CLSP/mmBERT/blob/main/LICENSE)） | `licenses/mmBERT-MIT.txt` |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime)（ネイティブ版・C# バインディング、MIT） | `licenses/onnxruntime-LICENSE`、`licenses/onnxruntime-ThirdPartyNotices.txt` |
| [.NET Runtime](https://github.com/dotnet/runtime)（MIT） | `licenses/netcore-LICENSE.txt`、`licenses/netcore-THIRD-PARTY-NOTICES.txt` |
| [Windows Desktop Runtime](https://github.com/dotnet/windowsdesktop)（MIT） | `licenses/windowsdesktop-LICENSE.txt` |
| [Windows SDK for .NET](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref)（`Microsoft.Windows.SDK.NET.dll`） | [Microsoft Windows SDK License](https://aka.ms/WinSDKLicenseURL) |
| [C#/WinRT](https://github.com/microsoft/CsWinRT)（`WinRT.Runtime.dll`、MIT） | 下記のライセンス |
| [System.Numerics.Tensors](https://www.nuget.org/packages/System.Numerics.Tensors/)（MIT） | `licenses/tensors-LICENSE.txt`、`licenses/tensors-THIRD-PARTY-NOTICES.txt` |

`models/mmbert.onnx` は [ONNX CommunityのINT8版](https://huggingface.co/onnx-community/mmBERT-small-ONNX/tree/80c30b260b8c60d411beb0255f11bf52d214e483) の出力層を候補語の採点用に変更したものです。`models/mmbert.bpe` はトークナイザーをバイナリ化したものです。

## [C#/WinRT](https://github.com/microsoft/CsWinRT) と [KoeType](https://github.com/hamster-poodle/KoeType)

KoeTypeと共通の `Hamster.Spelling.dll` で表記判定と辞書管理を行います。モデル変換元とダウンロードボタンの原案もKoeTypeです。

MIT License

Copyright (c) Microsoft Corporation.

Copyright (c) 2026 hamster-poodle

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

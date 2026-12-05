# Third-party notices

SixPack is MIT. See [LICENSE](LICENSE). The pieces below are separate and stay under their own terms.

## 7-Zip 26.06

SixPack reads archives and disc images with `7z.dll` from [7-Zip](https://www.7-zip.org/) 26.06, delivered by the NuGet package `7z.Libs` 26.6.0. The DLL is copied to `x64\7z.dll` beside the application, with `x64\License.7z.txt` beside it. That license file is also stored at [third-party/7-zip/License.txt](third-party/7-zip/License.txt).

7-Zip Copyright (C) 1999-2026 Igor Pavlov.

`7z.dll` is mostly the GNU Lesser General Public License, version 2.1 or any later version. Some code in the DLL is BSD 2-clause (XXH64, Yann Collet) or BSD 3-clause (LZFSE from Apple, Zstandard from Facebook). The RAR reader is LGPL plus Alexander Roshal's restriction, quoted in the 7-Zip license file:

> The unRAR sources cannot be used to re-create the RAR compression algorithm, which is proprietary. Distribution of modified unRAR sources in separate form or as a part of other software is permitted, provided that it is clearly stated in the documentation and source comments that the code may not be used to develop a RAR (WinRAR) compatible archiver.

SixPack only reads archives. It does not create RAR archives, and it does not modify `7z.dll`. You can replace `x64\7z.dll` with another build of the 7-Zip library. Source for this version is published at <https://www.7-zip.org/download.html>. The GNU LGPL 2.1 text is at <https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html>, which is where the 7-Zip license file tells recipients to get it.

The `7z.Libs` packaging itself is MIT, Copyright (c) 2015-2026 Denis Kuzmin. SixPack does not ship that package's build scripts. The binary it ships is 7-Zip.

## SevenZipExtractor 1.0.19

The C# calls into `7z.dll` go through [SevenZipExtractor](https://www.nuget.org/packages/SevenZipExtractor) 1.0.19. That wrapper is MIT. SixPack does not use the older `7z.dll` that package contains.

```
MIT License

Copyright (c) 2017 Alexander Selishchev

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

# Third-party notices

SixPack is MIT. See [LICENSE](LICENSE). The pieces below are separate and stay under their own terms.

## 7-Zip 26.06

SixPack reads archives and disc images with `7z.dll` from [7-Zip](https://www.7-zip.org/) 26.06, delivered by the NuGet package `7z.Libs` 26.6.0. The DLL is copied to `x64\7z.dll` beside the application, with `x64\License.7z.txt` beside it. That license file is also stored at [third-party/7-zip/License.txt](third-party/7-zip/License.txt).

7-Zip Copyright (C) 1999-2026 Igor Pavlov.

`7z.dll` is mostly the GNU Lesser General Public License, version 2.1 or any later version. Some code in the DLL is BSD 2-clause (XXH64, Yann Collet) or BSD 3-clause (LZFSE from Apple, Zstandard from Facebook). The RAR reader is LGPL plus Alexander Roshal's restriction, quoted in the 7-Zip license file:

> The unRAR sources cannot be used to re-create the RAR compression algorithm, which is proprietary. Distribution of modified unRAR sources in separate form or as a part of other software is permitted, provided that it is clearly stated in the documentation and source comments that the code may not be used to develop a RAR (WinRAR) compatible archiver.

SixPack only reads archives. It does not create RAR archives, and it does not modify `7z.dll`. You can replace `x64\7z.dll` with another build of the 7-Zip library. Source for this version is published at <https://www.7-zip.org/download.html>. The GNU LGPL 2.1 text is at <https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html>, which is where the 7-Zip license file tells recipients to get it.

The `7z.Libs` packaging itself is MIT, Copyright (c) 2015-2026 Denis Kuzmin. SixPack does not ship that package's build scripts. The binary it ships is 7-Zip.

## Windows SDK packaging tools

SixPack packs and signs an MSIX with `makeappx.exe` and `signtool.exe` from the NuGet package `Microsoft.Windows.SDK.BuildTools` 10.0.28000.3231. The Windows Packaging Tools from that package are copied, unmodified, to `tools\windows-sdk` beside the application. A Windows SDK install is not required.

© Microsoft Corporation. All rights reserved.

The package license is <https://aka.ms/WinSDKLicenseURL>. Third-party notices for code in the SDK are at <https://aka.ms/thirdpartynotices>. The same copyright and both links are stored at [third-party/windows-sdk/NOTICE.txt](third-party/windows-sdk/NOTICE.txt) and copied beside the tools.

The Windows SDK license requires a program that redistributes these tools to display that program's own copyright notice, and it forbids removing copyright notices from the tools. SixPack's copyright is in [LICENSE](LICENSE). The tool binaries are not modified, so the Microsoft copyright in their version resources stays. SixPack is not a Microsoft product, and the tools are used only to pack and sign MSIX packages.

## InstallShield 3 archives

7-Zip does not read InstallShield 3 packages. SixPack reads those with C# translations of two permissive readers. The translations are marked as altered, and the upstream licenses are kept beside them.

`DATA.Z` and `JETISAM.Z` use the Z layout from [unshieldv3](https://github.com/wfr/unshieldv3) by Wolfgang Frisch, Copyright (c) 2019. That code is Apache 2.0. See [third-party/unshieldv3/LICENSE](third-party/unshieldv3/LICENSE) and [third-party/unshieldv3/NOTICE](third-party/unshieldv3/NOTICE). The directory id in each file record follows [Deark](https://github.com/jsummers/deark)'s `is_z` module, Copyright (C) 2021 Jason Summers.

`_INST32I.EX_` uses Deark's `is_instarch` module, Copyright (C) 2021 Jason Summers. Deark is MIT. See [third-party/deark/COPYING](third-party/deark/COPYING) and [third-party/deark/NOTICE](third-party/deark/NOTICE).

Compressed members use a C# translation of `blast.c` 1.3 by Mark Adler, Copyright (C) 2003, 2012, 2013. That decompression code is the zlib license. See [third-party/blast/blast.h](third-party/blast/blast.h) and [third-party/blast/NOTICE](third-party/blast/NOTICE).

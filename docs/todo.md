# Open work

Written 2026-12-05. Measured detail stays in `docs/notes.md`. This list is the work still to do.

The four items under "Package fixes" are bugs in the package we ship. They apply on every build. The items under "Choices" are optional, and the options page is where a user turns them on.

## Package fixes

1. **Restore the default SourceSafe database.** Opening SourceSafe shows a dialog that `VSS\data\um.dat` is missing. `srcsafe.ini` still sets `Data_Path` to `data`. Put these eight catalog rows back: `data/a/aaaaaaaa`, `um.dat`, `names.dat`, `rights.dat`, `rights.bak`, `status.dat`, `crcs.dat`, and `version.dat`. Stop deleting them in `Remove-DefaultSourceSafeDatabase`. `Catalog_lists_decoded_vfs_paths` locks their absence and has to change with them.

2. **Let Visual Modeler read `Virtual Path Map`.** Help > About shows "Unable to open $VSADDIN_SCRIPT_PATH\RVBAbout.ebx". `RVBABOUT.EBX` is already in the catalog. `VSADDIN_SCRIPT_PATH` is a value under `HKCU\Software\Microsoft\Visual Modeler\Virtual Path Map`, and the value is the `vmodeler` folder. The name is still in `catalog/User.dat` and `catalog/Registry.dat`. `MSVM.EXE` opens that key with full access, the package denies the open, and the stock `RegLegacyFixups` rule does not match the package `HKCU` path. Downgrade that open in our own fixup, then recheck Help > About. The same start also shows "Failed to update the system registry" because writes to the `Rose.*` class keys are denied. Report success for those writes. `docs/problems.md` in the private repo has the captures.

3. **Give the measured settings a per-user place to write.** On a normal install, UAC redirects `ROSE.INI` and `VB.INI` into `VirtualStore`. Inside the package those writes are denied, so the settings never stick. Redirect the writes already measured. `foxuser` in FoxPro is the same class of file once a write to it has been recorded. Leave every other file read-only.

4. **Check the Visual C++ debugger pair.** After Service Pack 6, a mismatched `DM.dll` and `TLLOC.dll` in `Common\MSDev98\Bin` leaves a debugged process that Task Manager cannot end. Both files are already catalog rows. Compare them with the Service Pack 6 pair. Replace `TLLOC.DLL` only when it is the older build. Leave the row alone when they already match.

## Choices

An options page in the wizard, before Build, lists these. Each one is off until the user turns it on. The page says what the choice changes. The four package fixes are not on this page.

5. **Options page.** One step, or a section on Build, with a switch for each choice below. The choice is stored in `ISettingsStore` and passed into the build. A choice that needs files the user has not supplied shows up on the missing list the same way the mouse-wheel add-in does.

6. **DPI scaling for the designers.** `VB6.EXE` and `MSDEV.EXE` are DPI-unaware, and Windows stretches them, which makes the form designer sluggish and the designed sizes disagree with the running form. Turning scaling off for those two programs makes the designer accurate and makes the window small on a high-DPI screen. Default off.

7. **Short path for the two Visual Modeler compiler DLLs.** `RSCNCM22.DLL` and `RSCNRN22.DLL` never load because the package path is longer than the buffer those calls use. A fixup can hand those two loads a shorter path. Keep it to the calls already measured. Default off until that fixup exists.

8. **Tell the user when a project cannot load the common controls.** A `.vbp` pinned to `MSCOMCTL.OCX` type library 2.0, or one with `NoControlUpgrade=1`, will not load the KB3096896 control. SixPack does not rewrite the user's project. The app can explain the two edits when this comes up. Old `.hlp` help stays a note on the same page: Windows ships a `winhlp32.exe` stub, and the package does not replace it.

9. **Visual C++ 6.0 Processor Pack, as an optional slipstream.** The pack adds the MMX, SSE, and 3DNow! intrinsic headers and its own `C2.DLL` back end. Microsoft shipped it for Service Pack 5 only. Installing Service Pack 6 removes it, and the pack's own setup stops when `HKLM\SOFTWARE\Microsoft\VisualStudio\6.0\ServicePacks` says 6 (KB 872907). SixPack does not run that setup and does not change that registry value.

   The catalog `C2.DLL` is already the Service Pack 6 back end. Service Pack 6 ships it as `msvcep.dll`, and the Service Pack 6 installer copies that file onto `VC98\Bin\C2.DLL`. The Processor Pack's `C2.DLL` is a different file. Turning the option on means overlaying the pack's headers and, only if a compile test passes, its `C2.DLL` in place of the Service Pack 6 row.

   Before the switch exists, diff the pack against the Service Pack 6 files and compile a small file that uses an intrinsic. One public portable-install note says a raw Service Pack 6 extract fails with `C1900` (front end `19991026`, back end `19970710`) until the pack's `C2.DLL` is copied over. That extract never did the installer's `msvcep.dll` rename, which this catalog already has, so that report is not a reason to replace the row on its own. The user's copy of the pack is the source, the same way the service packs are. The files stay out of the repository.

## Already recorded, still open

10. **Product ID.** The four program resources stay the unstamped media bytes. SixPack asks for the 20 digits when the registration value is known, and writes them with Offreg. The value to replace is not `UseSearchPath#1`. Name the value when the hive template is edited.

11. **Install the package from SixPack.** `IPackageInstaller` is not in the first slice. A finished build shows the path and can open the folder. Sideload, and trusting the certificate for the machine, wait.

12. **VB6 Data View.** One dialog on start: "Method '~' of object '~' failed", from `DATAVIEW.DLL`. The private `docs/status.md` has the next capture to take. Not investigated since the x64 package.

13. **`MFCANS32.DLL`.** `Common\VSS\win32\SSVB.DLL` imports it. It is not on the three discs. Check `SysWOW64` and `System32` on a machine that has it. VB6 itself loads SourceSafe through `VBSCC.DLL`. Confirm whether Tools > SourceSafe needs `SSVB.DLL` before adding a catalog row.

14. **Retest Visual C++ and FoxPro** in the x64 package after the package fixes above. `tests\vc6\Hello.dsw` is the C++ check.

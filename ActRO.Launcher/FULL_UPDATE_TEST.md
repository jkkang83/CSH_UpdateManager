# Full binary update V1 (TEST only)

Scope: signed package type full, containing **all existing** root CSH030Ex.exe, root DLLs and DLLs inside dll/ (including unchanged binaries). It is not an unrestricted full-folder overwrite. Both clean build folders must contain identical supported binary paths. Any non-supported difference (except ignored PDBs), addition or deletion blocks generation. Resources, XML, config, settings, recipe, model and calibration data are never overwritten or rolled back by Full V1. If these must change, stop and review the deployment policy. Test on local fixed-disk TEST_ copies only. No automatic execution or forced termination.

1. Save the previous and newer build folders, with ProductVersion YYYY style YYMMDDNN increasing, both containing FAutoLearn.dll.
2. Build both tools, copy TrustedSigner.cer next to both actual EXE files. Use signing PC's CurrentUser private key.
3. Patch Maker: select previous/new Release, check Full (EXE/DLL 전체), compare, verify review count 0, generate signed Full ZIP. The file list contains unchanged DLLs too.
4. Close all inspection processes. Make a fresh TEST_ copy of the old Release (not an active equipment folder). Select its EXE in Launcher. Update with Full ZIP. Verify version and backup path; _full_snapshot contains the entire prior test folder; only changed binaries are replaced. Check a separate test-only settings file placed in the installed copy is unchanged.
5. Rollback: select the Full backup, confirm old version/hash and unchanged local settings. A new full snapshot of the current installation is saved before rollback.
6. Regression: ordinary Patch mode remains limited to the two original files. Test rejected unsigned or altered ZIP, wrong base/different installed DLL, added/removed build DLL, changed Resources/config in build comparison, running application, non-TEST folder, low disk (must fail before replacement if snapshot fails).
7. Do not simulate a power cut on an active machine. If a controlled offline failure is tested, marker must block Run until recovery and original version/hash are verified. Save both backup and logs.

Limits: max 2000 package entries, 256 MiB each, 1 GiB total uncompressed binaries. Full rollback changes binaries only, not the local configuration in the snapshot. Full snapshot is an ordinary file copy (not a volume, ACL or system image); keep sufficient local free space for snapshot, binary backup and staging. No automatic cleanup, deletion, new binary installation, or production authorization.

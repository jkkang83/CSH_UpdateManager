# Patch Maker V1 (시험용)
기존 Launcher 프로젝트를 수정하지 않습니다. Visual Studio에서 Solution을 열고 ActRO.PatchMaker를 시작 프로젝트로 지정하세요. .NET Framework 4.8 필요.

## 시험
연구소에서 승인된 두 Release의 복사본을 사용합니다. 두 CSH030Ex.exe의 ProductVersion은 YYMMDDNN 형식이고 신규 버전이 더 높아야 합니다. 기존/신규 폴더를 선택해 비교합니다.
- CSH030Ex.exe 및 FAutoLearn.dll 중 내용이 달라진 기존 파일만 포함합니다.
- SHA-256으로 비교하며 .pdb만 제외합니다. 그 외 파일의 추가, 삭제, 수정은 검토 대상으로 표시하여 시험 ZIP 생성을 차단합니다. 다른 DLL이 매번 재빌드되어 달라지는 경우 향후 의존성 정책을 확정 후 지원합니다.
- 파일 교체, 설치, 삭제는 수행하지 않습니다. Release 외부 경로에 TEST_*.zip을 생성합니다.
- ZIP에는 Version.json, payload/CSH030Ex.exe, 변경된 경우 payload/FAutoLearn.dll이 들어갑니다.
- Version.json에는 시작/대상 버전, SHA-256 전후 값 및 파일 크기, testOnly=true가 포함됩니다. 실제 운영용 서명·인증 및 승인 절차는 아직 없습니다. 배포하지 마세요.

## 검증할 항목
정상 두 파일 변경, EXE만 변경, PDB만 변경, 다른 DLL 변경/추가/삭제, 동일 버전, 잘못된 버전, ZIP 생성 경로가 Release 내부인 경우, 기존 ZIP 존재, ZIP 파일 SHA-256.
이전 승인 Release가 없으면 이 방식으로 이전 버전용 패치를 생성할 수 없습니다.
Windows 빌드 및 실제 Release 비교 테스트는 미수행.

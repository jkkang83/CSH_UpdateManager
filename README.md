# ActRO CS-HEAD Update Manager – Phase 2.1 / Status Monitor

2026-12-21: 연구소 상태 조회 개발 착수. 자세한 시험 절차: [PHASE2_MONITOR_TEST.md](ActRO.CentralManager/PHASE2_MONITOR_TEST.md).
1단계 Local Patch/Full Update, Rollback, 서명 검증 정상 경로 시험 완료 (12/18).
아래 내용은 Phase 1 초기 개발 이력이며 최신 기능 범위와는 다를 수 있다.

개발 시작 버전 (2026-12-17)

## 이번 구현 범위
- CSH030Ex.exe 경로 지정 및 사용자별 저장
- 실행 파일의 File Version 표시 (검사 화면의 SW Version과 같다고 가정하지 않음)
- CSH030Ex 실행, 현재 프로세스 상태 확인, 중복 실행 방지(같은 Windows 세션 기준의 Launcher Mutex + 시스템 프로세스 검사)
- 실행 파일 폴더를 WorkingDirectory로 지정
- 실행 이력 기록: %LOCALAPPDATA%\ActRO\CSH030ExLauncher\Launcher.log
- Update / Rollback은 개발 예정이며 버튼 비활성화. 기존 Release는 변경하지 않음.
- 검사 프로그램 종료, 재가동, Windows 자동 시작, 네트워크 전송 및 설비 상태 자동 검증은 미구현.

## 빌드 / 시험
1. Windows + Visual Studio 2019/2022의 .NET Desktop Development 및 .NET Framework 4.8 Targeting Pack 설치.
2. ActRO.Launcher.sln 열기. Release / Any CPU 선택 후 빌드.
3. bin\Release\ActRO_UpdateManager.exe 및 .exe.config를 시험 위치에 복사.
4. 기본 구조: ActRO_UpdateManager.exe와 같은 폴더 아래 Release\CSH030Ex.exe. 기존 위치가 다르면 찾아보기로 선택.
5. **연구소 격리된 시험 PC에서 먼저** 실행. 장비가 안전하고 검사 시작 가능한 상태임을 확인한 뒤 Run.
6. 생산 장비에는 PL 검토·고객 승인 및 정상동작 검증 후 적용.

## 검증 체크리스트
- 경로 미지정/파일 없음: Run 비활성
- 실제 CSH030Ex.exe 선택: File Version 표시, 경로 유지
- Run 후 같은 EXE 프로세스 감지: Run 비활성
- 다른 경로의 동일 이름 프로세스 또는 접근 불가 상태: Run 차단
- 프로그램 정상 종료 후 상태 갱신: Run 활성
- 다른 Launcher 실행: 동일 세션에서 차단
- 실행 실패 시 오류 표시 및 로그 기록
- 실제 SW 실행, TP 연결 및 검사 정상 여부는 작업자 별도 확인.
- 외부 실행과 동시에 경쟁하는 경우 완전한 중복 방지를 보장하지 않음. 나중에 검사 앱 자체 Mutex/IPC와 연동 권장.

## 다음 개발
1. 검사 SW 내부 버전 및 안전 종료 상태 확인 방식 결정.
2. Patch Maker: 승인된 두 Release의 파일 SHA-256 비교, 보호 파일 제외, Version.json 및 서명된 Patch.zip 생성.
3. Local Update: 서명·기준 버전·해시 검증, 승인·정상 종료 확인, 지정 파일 백업/교체, 검증 및 Rollback. 전원/설치 중단 복구도 포함.
4. Full Update 및 재실행/검사 정상 확인.
5. 2단계의 승인된 네트워크 배포와 연동할 수 있도록 설치 로직과 패키지 전달을 분리.

## 제한
대상 프레임워크는 현장 PC 구성 미확인 상태에서 제안한 .NET Framework 4.8. 실제 Windows 빌드 및 설비 테스트는 아직 수행하지 않음.

### Phase 2.2 중앙 배포 (TEST)
선택 PC에 ZIP과 요청을 전달하고, 각 Launcher에서 '중앙 Update'를 눌러 기존 서명·해시·버전 검증 및 작업자 승인 후 TEST_ 복사본에만 설치합니다. 중앙 전송 성공은 설치 성공을 의미하지 않습니다. [시험 절차](ActRO.CentralManager/PHASE2_DEPLOY_TEST.md)를 참조하세요.

### Phase 2.3 자동 감지 및 승인 (TEST)
Launcher가 10초마다 승인된 공유 경로의 PC별 배포 요청만 조회합니다. 기본은 알림 + 중앙 Update 수동 승인, 선택적으로 이번 실행 동안 활성 Launcher 창에서 자동 승인창을 열 수 있습니다. 검사 중/복구 필요/비시험 경로에서는 설치하지 않으며 모든 설치는 서명·기준 해시 검증 및 작업자 승인 후 실행합니다. [시험 절차](ActRO.CentralManager/PHASE2_3_AUTO_DETECT_TEST.md)를 참조하세요.

### Phase 2.4 중앙 승인 자동 Update (TEST)
이번 Launcher 실행 동안 자동 Update를 켠 PC는 서명된 중앙 요청과 패키지를 검증한 뒤 정상 종료(필요한 경우) 및 설치를 진행합니다. 기본 OFF, 정상 종료 최대 30초, 강제 종료/자동 Run 없음. 중앙 Manager도 기존 공개 인증서와 관리자 개인 키를 이용해 요청을 자동 서명합니다. [시험 절차](ActRO.CentralManager/PHASE2_4_AUTO_UPDATE_TEST.md)를 참조하세요.

### Phase 2.5 중앙 배포 이력 / 자동 Run (TEST)
서명 ZIP 기준/목표 버전 확인, 최근 배포 진행률, PC별 이력 및 CSV, 실패 PC 선택을 지원합니다. 자동 Run은 별도 TEST 옵션과 서명된 중앙 허용이 모두 필요하며, 실제 검사 안전/정상 상태는 자동 판정하지 않습니다. [시험 절차](ActRO.CentralManager/PHASE2_5_HISTORY_AUTO_RUN_TEST.md)를 참조하세요.

### Phase 2.6 Launcher 권한 분리 (TEST)
일반 권한 Launcher의 중앙 통신과 세션 단위 관리자 Helper의 로컬 작업을 분리합니다. 최초 1회 UAC 승인 후 기존 자동 Update/Run을 수행하도록 구성하며 보호된 시험용 설치 경로와 승인 서명을 유지합니다. [시험 및 설치 절차](ActRO.Launcher/PHASE2_6_PRIVILEGE_TEST.md)를 참조하세요. Windows 현장 검증 전입니다.


### Phase 2.6.1 기존 TEST Release 경로 유지 (TEST)
검사 프로그램 경로를 변경하지 않고 관리자 등록/보호 후 기존 자동 Update 및 Run을 사용합니다. [설치 및 검증 절차](ActRO.Launcher/PHASE2_6_1_TEST_KR.md).


### Phase 2.6.2 One-Click Setup (TEST)
Launcher 버튼에서 최초 보호 Helper 설치 및 등록을 진행합니다. [설치 및 시험 절차](ActRO.Launcher/PHASE2_6_2_TEST_KR.md).

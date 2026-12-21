# Phase 2.1 — Central Manager 상태 조회 (연구소 시험 전용)

기준 커밋: 2d9213bd4c02ba70f2ef07903ba9cf974aa4dac3
대상: Windows / WinForms / .NET Framework 4.8 / C# 7.3
이번 단계는 상태 보고 및 조회만 구현한다. 원격 설치, 원격 Rollback, 원격 Run/종료는 구현하지 않는다.
Launcher의 PatchInstaller, ApplicationLauncher 및 PatchMaker는 변경하지 않는다.
기존 시험용 TEST_ 제한과 전자서명 및 복구 정책을 유지한다.

## 1. 빌드
- ActRO.Launcher.sln을 닫았다 다시 열고, 3개 프로젝트가 표시되는지 확인.
- Debug 또는 Release / Any CPU 선택 후 솔루션 다시 빌드.
- ActRO.CentralManager/bin/Release/ActRO_CentralManager.exe: 중앙 조회 프로그램.
- ActRO.Launcher/bin/Release/ActRO_UpdateManager.exe 및 config: 시험 PC에서 실행.
- 기존 Local Update 시험에 사용한 TrustedSigner.cer는 승인된 공개 인증서 원본으로 유지한다. 상태 보고만 할 때에는 인증서가 필요하지 않다.
- 개인 키 또는 인증서 개인키 파일을 테스트 공유 폴더에 넣지 않는다.

## 2. 연구소 최초 시험 (중앙 PC 한 대부터)
1. PL이 승인한 중앙 PC에 상태 보고 전용 폴더를 만든다. 예: C:\ActRO_Update_Status.
2. 회사 IT 정책에 따라 Windows SMB 공유 및 NTFS 권한을 설정한다. 예: 공유 이름 ActRO_Update_Status.
   - Launcher를 실행하는 승인 계정은 이 폴더에 파일 생성, 변경, 삭제/이름 변경 권한 필요 (임시 파일 및 원자적 교체).
   - Central Manager 조회 계정은 읽기 권한 필요. 기존 검사 폴더를 공유하지 않는다.
   - Everyone/Guest 전체 권한, 방화벽 해제, 인터넷 공개 금지. 별도 자격 증명을 앱에 저장하지 않는다.
3. PC 이름: Git Bash/명령 프롬프트에서 hostname. UNC 예: \\KANGJAE\ActRO_Update_Status (실제 이름으로 교체).
4. 동일 PC에서 Launcher 실행. TEST_ Release 사본의 CSH030Ex.exe 경로 지정.
5. Launcher의 중앙 연결 설정을 열어 실제 UNC 경로 저장. 기본은 OFF. 약 5초마다 status_<PC이름>.json 생성/갱신.
6. Central Manager 실행, PC 등록에서 Site/설비, Launcher PC 이름, 동일 UNC 경로 입력.
7. Online / SW Version / Launcher 상태 / 최근 보고 시각이 표시되는지 확인.
8. 다음으로 승인된 연구소 시험 PC 1대에 Launcher를 배치하여 동일 공유 경로 설정 후 중앙 등록.
   (공유 파일의 PC 이름은 Windows hostname에 따라 구분한다. 동일 공유 폴더 내 PC 이름 중복은 금지.)
9. TP 중계를 모의시험하는 경우 중앙 PC 대신 별도 Windows PC의 승인된 공유 폴더를 설정한다.
   양쪽이 해당 공유 폴더에 접근할 수 있어야 한다. TP에는 새 프로그램이 필요하지 않다.

## 3. 시험 체크리스트
- 기본 OFF: 설정 전에는 네트워크 연결/파일 생성 없음.
- 정상: Launcher 중앙 보고 OK; Central Online; Launcher 화면과 SW Version 동일.
- 파일 없음/권한 없음/연결 불가: 오류 또는 미확인, 프로그램 UI는 계속 동작.
- Launcher 종료/보고 OFF: 마지막 보고 후 20초 초과 시 Stale (조회 주기 때문에 최대 약 25초, SMB 지연 시 더 오래 걸릴 수 있음).
- 재실행/권한 또는 네트워크 회복: 자동 Online 복귀.
- Windows UTC 시간 동기화 확인. 미래 15초 초과 보고는 Clock error.
- 서로 다른 PC 2대 이상 등록 시 개별 보고 확인. 중앙 프로그램 종료 및 재시작 시 등록 유지.
- 기존 Local Run, Update, Rollback, 복구는 시험 환경에서 회귀 시험.
- 안전한 시험 상태에서 정상 Patch/Full Update 및 Rollback 후 중앙 SW Version 갱신 확인.
- 동일 이름 중복 등록 방지. 등록 삭제는 중앙 로컬 설정만 삭제, 원격 파일은 삭제하지 않는다.

## 4. 제한사항
- Online은 최신 heartbeat를 공유 폴더에서 읽었다는 뜻이다. 실제 검사 진행/설비 안전을 뜻하지 않는다.
- Running은 검사 SW 프로세스가 실행 중인 상태이며 실제 검사 중인지 구분하지 않는다.
- Busy에서는 버전 "-" 표시 (파일 교체 중의 일시적인 버전을 정상 버전으로 간주하지 않음).
- 상태 JSON은 서명되지 않으며 승인된 SMB/NTFS 권한에 의존한다. 안전 승인/버전 검증/원격 제어 판단 근거로 쓰지 않는다.
- 시스템 시간이 동기화되어 있어야 한다. SMB 작업은 백그라운드에서 실행되며 연결 불가 시 Windows SMB의 자체 응답 대기 시간이 적용된다.
  Central 화면은 10초 초과 조회를 Timeout으로 표시하지만 OS 작업 자체는 강제 종료하지 않는다.
- PC당 동시 조회 1개, 전체 등록 20대 제한 (연구소 시험용). 배포 단계에서 규모/권한/인증 정책을 별도 검증한다.
- Launcher는 접속 재시도 시 별도 설치나 검사를 수행하지 않는다.
- Central은 공유 폴더를 읽기만 한다. 상태 보고 중 OFF로 바꿀 경우 이미 진행 중인 전송 1건은 완료될 수 있고 이후 새 전송은 하지 않는다.
- Windows 빌드 및 실제 SMB 현장 검증은 사용자 시험 필요.

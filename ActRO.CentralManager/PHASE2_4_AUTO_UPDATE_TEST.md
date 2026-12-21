# Phase 2.4 TEST – 중앙 승인 자동 Update

## 범위
- Phase 2.3 연구소 2대 시험: Completed/Cancelled, Running 중 WaitingReady, 정상 종료 후 자동 승인 및 설치 성공 (사용자 확인, 2026-12-21).
- Phase 2.4: 기존 10초 감지/5초 보고, TEST_ 로컬 복사본 제한, 백업·Rollback·중단 복구·해시/버전 검증 유지.
- 자동 Update 체크박스 기본 OFF, 이번 Launcher 실행만 유효. 체크 시 최초 1회 활성화 확인(아니요 기본), 경로/공유 설정 변경 또는 재시작 시 해제. 유효한 기존 대기 요청도 처리될 수 있으므로 초기 버전과 요청 확인 후 체크.
- ON: Launcher가 비활성/최소화 상태여도 서명 요청+ZIP+기준 파일 사전 검증 → 정확히 하나의 대상 프로세스에 정상 종료 요청 → 최대 30초 종료 확인 → 최신 요청 재검증 → 기존 설치/백업 로직. 현장 설치 승인창, 성공/실패 팝업, 강제 Kill, 자동 Run 없음. OFF: 기존 중앙 Update 수동 승인만 허용. 자동 모드 중 작업 버튼/설정 변경 제한.
- 로그와 중앙 배포 상태로 결과 확인. Stopping 추가. 정상 종료가 빠르면 5초 상태 보고 주기로 인해 Stopping이 표시되지 않을 수 있음. 중복 ID는 종료 요청 전부터 기록하여 재시작 후에도 반복 종료/설치 금지.
- 사전검증 실패 시 종료 요청 자체를 보내지 않음. 종료 불가, 접근 오류, 요청 교체/만료, 설치 오류 시 중단. 종료 이후 오류가 나면 프로그램이 종료 상태로 남을 수 있으며 자동 재실행하지 않음.

## 인증서 및 배포 호환성
1. 기존 Patch Maker의 ZIP 자동 서명 방식은 그대로 사용. 중앙 Manager도 배포 승인 시 대상 PC/ID/UTC/ZIP 크기/SHA-256을 RSA SHA-256으로 자동 서명한다. 서로 다른 서명 데이터 형식을 사용.
2. 기존 시험용 TrustedSigner.cer를 중앙 PC의 ActRO.CentralManager 실제 실행 EXE 폴더에도 1회 복사. Patch Maker/Launcher 공개 인증서는 기존 그대로. 중앙 Manager를 실행하는 Windows 계정의 CurrentUser\\My에 동일 인증서의 개인 키가 있어야 함(기존 Patch Maker 서명 계정 사용). 개인 키는 원격 PC, 공유 폴더, Git에 복사 금지.
3. 요청 JSON Schema 2로 변경. Phase 2.3 및 이전 무서명 요청은 Phase 2.4에서 거부. Phase 2.4 요청은 Phase 2.3 Launcher에서도 거부되므로 중앙/원격 모두 Rebuild 후 **새 배포 ID** 생성 필요. 기존 서명 ZIP 재사용 가능.
4. 상태 보고 자체의 인증과 공유 폴더 ACL 분리는 아직 미구현. 중앙의 Auto ON/OFF 표시는 Launcher 보고값이며 별도의 권한 증거는 아님. 키를 보유한 승인 계정, 보호된 EXE/공개 인증서/로컬 기록 경로 관리가 필요.

## 시험 순서 (실제 설비 미연결 연구소 TEST 복사본만)
1. 중앙+원격 Launcher 종료, 패치 적용, 전체 Rebuild; 기존 TrustedSigner.cer와 설정 유지. 위 중앙 인증서 배치 확인.
2. 두 TEST_ 복사본 26121601로 Rollback 후 기준 해시가 동일한 서명 ZIP(26121701) 준비. 자동 Update OFF에서 새 배포, 10~20초 이후 Pending 확인, 수동 승인 없이 파일 변동/종료 없음 확인. 수동 Update를 선택하면 기존 승인창 정상 동작.
3. 두 PC 용 새 배포 전에 필요시 Rollback. 각 Launcher에서 자동 Update 체크(최초 1회 확인), 중앙에는 Auto ON 보고 확인. 테스트 PC 한 대에서 검사 프로그램 Run, 다른 한 대 Ready 유지. 설비 미연결 확인.
4. 중앙 선택 PC 배포에서 대상 및 안전 상태 확인 후 승인. 각 PC에서 검증 및 자동 설치. Running PC는 정상 종료 후 설치, Ready PC는 바로 설치. 중앙 Completed 2대/26121701/Ready, 로컬 Backup/로그 확인. 자동 실행하지 않는 것 확인.
5. 원격 Launcher 최소화 상태에서도 4번 정상 동작 확인.
6. 종료 거부 또는 검사 앱 응답 지연이 있는 시험 대상에서 최대 30초 후 Failed, SW Version 및 기존 파일 유지, 강제 종료 없음, 동일 ID 자동 반복 없음 확인. 실제 생산 장비에서는 시험 금지.
7. 기준 해시 불일치, 미서명 ZIP, 서명/요청 JSON(PC/ID/시간/해시/크기) 변조: 모두 설치 및 자동 종료 없음. 요청 JSON을 복사해 테스트할 때는 새 ID/기준 상태로 진행. 서명 오류는 배포 감지 실패(로컬 툴팁)에 표시될 수 있음.
8. Launcher 재시작 시 자동 Update OFF; 체크 후 이전 Completed/Failed/Interrupted ID 중복 처리 금지. 새 배포 ID로 재시험.
9. TEST_ 아닌 Release, 백업 경로, 다른 경로의 동일 이름 프로세스, 복구 필요 상태에서는 자동 설치/종료 없음 확인.

## 제한
- 정상 종료 요청은 Windows CloseMainWindow 방식이며 검사/모션/제품 안전 상태를 판정하지 않는다. 운영 설비 적용 전 CSH030Ex API 종료 확인/안전 인터록, 역할 권한·ACL, 신뢰 키 관리, 감사/재시작 정책 확정 필요.
- 사용자가 요청한 검사 SW 내부 종료 팝업은 추후 API 개발에 반영.
- Windows .NET Framework 4.8 Rebuild 및 실환경 검증 필요.

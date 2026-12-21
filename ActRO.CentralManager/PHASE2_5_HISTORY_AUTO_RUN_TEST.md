# Phase 2.5 TEST – 중앙 배포 이력 및 자동 Run

## 개발 범위
- Phase 2.4: 연구소 2대 정상 종료/자동 Update 성공 (2026-12-21 사용자 확인).
- 중앙 Manager: 서명 ZIP의 Version.json을 검증해 기준/목표 Version 확인. 대상이 Online & Ready/Running이고 기준 버전이 같아야 새 배포 승인 가능. 승인 시점 ZIP SHA-256과 전송 후 SHA-256 비교.
- 최근 배포 ID의 완료/실패/미확인/완료율 표시. 배포 ID와 PC/공유 경로가 일치하는 최신 상태 보고만 이력에 반영. 완료는 중앙에서 목표 버전 일치 보고를 관측했을 때 기록하며 이후 Rollback은 현재 버전 표시로 따로 확인.
- 배포 이력/CSV: PC별 UTC, 이전/목표/보고 버전, 전송/설치 결과, 실패 상세(수신된 보고), Run 허용 및 실행 결과를 중앙 PC의 사용자별 LocalAppData/ActRO/CentralManager/deployment-history.json에 원자적으로 저장. 최대 2000건, 오류 또는 최대 건수 도달 시 신규 배포 차단. 기존 Phase 2.4 이력 자동 소급 없음. CSV는 보관용, 복구/재시도 명령 아님.
- 실패 PC 선택은 최신 배포 중 Online 실패 대상만 선택. 관리자가 기준 버전 및 복구 상태 확인 후 ZIP을 다시 선택하고 새 ID로 승인. 자동 재시도 없음. Run만 실패한 PC는 설치 재배포 대상이 아님.
- 이력은 중앙이 실제 수신한 보고 기준이며 오프라인/보고 유실은 미확인으로 남을 수 있음. 상태 보고 자체 인증과 ACL/감사 정책은 추후 적용.
- 자동 Run: Launcher에서 Auto Update ON일 때만 별도 체크 가능, 기본 OFF, 이번 실행만 적용. 자동 Update OFF/경로 변경/재시작 시 해제. 중앙 승인창에서 Auto Run 허용 대상 확인, 요청 Schema 3에 허용 플래그 서명. 두 조건이 모두 참인 경우만 자동 설치 완료 기록 후 서명 요청 재확인, TEST_ 경로/정상 종료/해시/버전/복구 상태 재검증 후 시작. Ready였던 PC도 허용 시 시작. 수동 설치/rollback/recovery/실패/취소/기존 처리 ID에서 자동 Run 없음. 자동 재시작 반복 없음.
- 설치 성공과 Run 결과 별도: Completed + NotRequested / Started / RunFailed / RunCheckRequired. Started는 시작 요청 및 프로세스 존재만 확인, 검사/안전 상태 정상 판단이 아님. 중단 시 자동 재실행 안 함.
- 기존 Schema 2 서명 요청은 설치만 가능(자동 Run 미허용). Schema 3 요청은 이전 Launcher가 거부하므로 중앙 및 원격 모두 Phase 2.5 Rebuild 필요. 기존 TrustedSigner.cer/개인키·서명 ZIP 재사용.

## 시험 (실제 설비와 분리된 TEST 복사본에서만)
1. 중앙/원격 Launcher 종료 → 최신 develop Phase 2.4에 패치 적용 → 전체 Rebuild. 인증서 확인. 두 PC 모두 Phase 2.5 실행. 기존 배포가 완료된 상태인지 확인 후 옵션 설정.
2. Rollback으로 두 TEST_ 버전을 26121601로 복원. Auto Update ON 양쪽, Auto Run은 한쪽만 ON. 중앙에 각각 표시 확인, 자동 Run 허용 대상이 정확한지 승인창 확인. Run ON 시험 PC의 검사 프로그램을 실행해 둔다.
3. 두 PC 선택 후 서명 ZIP 26121601 → 26121701 배포. 정상 종료 후 설치 및 백업, 중앙 Completed 2/2, Run ON만 Started 및 Running, Run OFF는 Ready/NotRequested 확인. Start 후 실제 검사 정상 여부는 별도 확인.
4. 중앙 배포 이력 열기, CSV 저장, Manager 재시작 후 이력 보존 확인. Rollback 후 이력의 완료/보고 버전은 과거 값, 메인 현재 버전은 변경됨 확인.
5. 기준 버전이 맞지 않는 PC 또는 무서명/변조 ZIP 중앙 요청 차단 확인. 원격 기존 파일 해시 불일치(실험 복사본)로 실패 보고 및 상세 표시 확인. 실패 PC 선택 후 복구/기준 파일 확인, 새 배포 시도. Run 실패/확인 필요는 설치 Completed와 분리됨 확인.
6. 종료 거부, 요청 교체/만료, 복구 필요, 설치 중단 및 이전 Schema 2 요청에서 자동 Run 금지 확인. 자동 Run 옵션 OFF 및 Launcher 재실행 초기화 확인.
7. 실제 현장 설비 적용은 API 안전 정지/재시작 인터록, 운영 승인, ACL 및 키 관리 검증 후 진행.

Windows .NET Framework 4.8 빌드/실환경 테스트는 사용자 환경에서 수행해야 함.

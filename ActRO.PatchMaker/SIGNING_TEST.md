# 패키지 서명 V1 – 연구소 테스트 전용
1. Windows PowerShell에서 아래 명령으로 시험용 인증서 한 번만 생성합니다.
   $cert = New-SelfSignedCertificate -Type Custom -Subject "CN=ActRO Update Test Signer" -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(1)
   Export-Certificate -Cert $cert -FilePath "$env:USERPROFILE\Downloads\TrustedSigner.cer"
2. 생성된 공개 인증서 TrustedSigner.cer만 Patch Maker 및 Launcher 각각의 실제 실행 파일 폴더에 복사합니다 (Debug/Release/x64에 따라 다름).
   Patch Maker는 같은 인증서의 개인 키를 CurrentUser\My 저장소에서 찾고 서명합니다.
   개인 키는 export하거나 고객 PC/Git에 복사하지 않습니다. 운영에서는 권한 제한된 인증서/키 관리 및 보호된 Launcher 설치 경로 필요.
3. 기존/신규 Release를 선택하고 비교한 뒤 '서명 Patch 생성'으로 TEST_SIGNED_*.zip을 만듭니다.
   Version.json의 원본 바이트에 RSA SHA-256 PKCS#1 서명. Version.sig 및 payload 포함.
4. Launcher에서 TEST_Release_26121601의 실행 파일을 선택, 서명 ZIP으로 Update.
5. 미서명 기존 ZIP, Version.sig 누락, Version.json 수정, 파일 변경, 신뢰 공개 인증서 변경/누락, 만료 인증서 모두 설치 차단 확인.
6. 기존 Rollback은 로컬 백업 및 파일 해시의 일치 검증 기능이며, 로컬 백업 메타데이터 자체는 서명되지 않음. 새 백업에 원본 PackageVersion.json 및 PackageVersion.sig 보관.
7. 테스트 인증서 자체 서명 방식은 외부 CA/인증서 체인 확인이 아니라 직접 설치한 공개 인증서를 신뢰하는 방식. Launcher 폴더 쓰기 권한이 있는 이용자는 신뢰 인증서 자체를 교체할 수 있으므로 운영 설치 전에 ACL·키 관리·인증서 교체/폐기 정책을 확정합니다.
8. 인증서 만료 후 신규 Update는 차단합니다. 타임스탬프 및 폐기 목록 검증은 미구현. 시험용 TEST_ 제한은 유지됩니다.
Windows 빌드 및 서명/설치 실증은 아직 미수행.

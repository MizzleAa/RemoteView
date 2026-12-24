# ADR-0004: 자격 증명 저장 — DPAPI(CurrentUser)

- 상태: 승인
- 날짜: 2026-12-18

## 맥락

mRemoteNG처럼 암호를 저장해 두고 바로 연결하고 싶다. 하지만 평문으로 저장하거나 앱 고정 키로 암호화하면 안전하지 않다.

## 결정

- 암호는 `ProtectedSecret { scheme: "dpapi-user-v1", data }` 형태로만 저장한다. DPAPI CurrentUser 범위에 앱 고유 엔트로피를 더한다.
- 복호화는 연결 직전에만 한다. 결과는 ActiveX(ClearTextPassword)에 넘긴 뒤 참조를 버린다. 로그·ToString·예외 메시지에는 넣지 않는다.
- 내보내기는 기본적으로 암호를 뺀다. 포함을 선택하면 사용자 패스프레이즈 기반 PBKDF2-SHA256(600,000회 이상)과 AES-GCM(96-bit nonce)으로 암호화한다.
- mRemoteNG 가져오기
  - AES-GCM(128-bit nonce, PBKDF2-SHA1, 기본 마스터 암호 "mR3m")을 해독한다.
  - .NET `AesGcm`은 96-bit nonce만 지원하므로 GCM 복호화는 직접 구현한다. 앱에는 BouncyCastle을 넣지 않고(가벼움), 테스트에서만 교차 검증에 쓴다.
  - 레거시 AES-CBC 형식도 지원한다.

## 대안

- Windows 자격 증명 관리자(TERMSRV/호스트): mstsc와 공유된다는 장점이 있지만, 연결 단위로 관리하고 백업·이동하기가 복잡하다 → P2 옵션
- 마스터 암호 기반 자체 암호화: 사용자가 매번 입력해야 한다 → 기각

## 결과

- (+) 사용자가 추가로 입력할 것이 없고, 같은 Windows 계정 안에서는 안전하다.
- (−) 다른 PC나 다른 계정에서는 복호화할 수 없다. 옮기려면 '암호 포함 내보내기'를 써야 한다.

## M4 확정 사항 (2026-12-19, 3·4단계)

근거와 세부 계약은 [plans/M4.md](../plans/M4.md) 부록 A.2, §4.3–4.5다.

- **mRemoteNG 형식** (Infrastructure `Import/MremoteNg/MremoteNgCrypto`)
  - AES-GCM(ConfVersion 2.6+): base64(salt 16 ‖ nonce 16 ‖ 암호문 ‖ tag 16), AAD = salt, 키 = PBKDF2-HMAC-SHA1(암호 바이트, salt, KdfIterations, 32바이트) → AES-256. 암호 바이트는 문자 하나당 1바이트다(BouncyCastle `Pkcs5PasswordToBytes`). 그래서 U+00FF를 넘는 문자가 든 암호는 잠금 해제에 실패한다(mRemoteNG도 그런 암호로 저장할 수 없다). KdfIterations는 1000 미만이면 1000, 1,000,000을 넘으면 지원하지 않는다.
  - 구형 AES-CBC(2.6 미만, 파일 전체 암호문): base64(IV 16 ‖ AES-128-CBC/PKCS7), 키 = MD5(UTF-8 암호).
  - DPAPI(`KeyProtection="Dpapi"`, mRemoteNG 1.78.2): base64(ProtectedData, CurrentUser, 엔트로피 없음). 다른 계정·PC의 파일은 `ImportException(UnsupportedEncryption, "Dpapi")`로 안내한다.
  - 마스터 암호 확인: 루트 `Protected`("ThisIsNotProtected"/"ThisIsProtected"를 암호화한 값). GCM은 태그 인증, CBC는 표지 문자열 비교, DPAPI는 "ThisIsNotProtected" 비교. 기본 암호는 "mR3m"이다.
- **지원 범위**: AES + GCM, 구형 CBC, DPAPI, 전체 파일 암호화(본문), 파일 전체 암호문(옛 형식). Twofish·Serpent 엔진과 CCM·EAX 모드는 `ImportException(UnsupportedEncryption, "<엔진>/<모드>")`로 안내한다(mRemoteNG에서 AES/GCM으로 바꿔 저장한 뒤 다시 가져오면 된다).
- **GCM 직접 구현**: .NET `AesGcm`은 96-bit nonce만 받으므로 NIST SP 800-38D대로 직접 구현했다(`GcmCipher`, 128-bit nonce는 GHASH로 J0를 만든다). 태그는 `CryptographicOperations.FixedTimeEquals`로 상수 시간에 비교하고, 맞기 전에는 평문을 만들지 않는다. GHASH 곱셈도 분기 없는 비트 연산이다.
- **BouncyCastle은 테스트 전용**: `BouncyCastle.Cryptography` 2.7.0(MIT)은 `RemoteView.Infrastructure.Tests`만 참조한다. 교차 검증(McGrew–Viega 벡터 18개, .NET AesGcm, BouncyCastle GcmBlockCipher)과 앱 구현과 독립적인 픽스처 암호화에만 쓴다. src가 참조하지 않음을 `NoBouncyCastleInSrcAssembliesTests`가 확인한다.
- **평문 처리**: 가져오기는 암호 값을 병렬로 해독하자마자 `ICredentialProtector`(DPAPI)로 보호하고 평문 참조를 버린다. 같은 암호인지 비교할 때는 그 가져오기에서만 쓰는 무작위 키의 HMAC 지문을 쓴다. 마스터 암호에서 만든 키 재료는 가져오기 세션을 Dispose할 때 0으로 지운다(.NET 문자열 자체는 지울 수 없다 — M4 R10). 로그에는 개수·방식·ConfVersion만 남긴다.
- **암호 포함 내보내기는 M4에서 제외한다**(M4 D6). 위 '결정'의 PBKDF2-SHA256 + AES-GCM(96-bit) 내보내기 형식은 PRD CM-13(P2, 제안)에서 다시 정한다. 같은 PC에서는 DPAPI로 충분하고, 다른 PC에서는 그 PC에서 confCons.xml을 다시 가져오면 된다.

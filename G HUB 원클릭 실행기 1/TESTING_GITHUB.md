# GitHub 자동 빌드·검사

## 자동 검사
- `tests/test_source_contract.py`: G HUB 대상 프로세스 제한, 설치 경로 검증 후 종료, 종료/재생성 반복 확인, 본체+Agent 안정성, 부팅 경합 완화 설정, 게임/입력 조작 API 부재 등을 확인합니다.
- `.github/workflows/windows-build-test.yml`: Windows 최신 러너에서 Python 정적 테스트를 실행하고 .NET Framework `csc.exe`로 EXE를 빌드한 뒤 산출물을 보관합니다.

## 현재 저장소
- 대상 저장소: `myeong4309-prog/GHubOneClick-` (비공개)
- 저장소가 비어 있는 상태로 확인되었습니다.
- 이 패키지를 저장소 기본 브랜치에 반영하면 push 이벤트로 자동 검사가 시작됩니다.

## 검증 범위의 한계
자동화는 소스 계약 테스트와 Windows 컴파일을 확인합니다. 실제 Windows 부팅 직후 실행, G HUB 장치/프로필 복구, MapleStory 동시 실행, Lua 매크로 작동은 사용자의 실제 PC에서 확인해야 합니다.

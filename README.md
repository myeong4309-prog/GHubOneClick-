# G HUB OneClick

Windows용 G HUB 초기화 원터치 실행기.

## 사용자 배포본
GitHub Actions의 최신 성공 실행에서 `GHubOneClick-release-package` artifact를 받으세요. ZIP을 풀면 `G HUB 원클릭 실행기` 폴더 하나가 생성되며, 폴더 최상위의 `G HUB 원클릭 실행기.exe`를 실행하면 됩니다.

배포 ZIP에는 사용자 설명서와 개발/인수인계 자료가 내부파일 폴더에 분류되어 있습니다. 빌드 스크립트, 테스트 원본, 저장소 파일은 사용자 배포 폴더에 노출하지 않습니다.

## 자동 검증
GitHub Actions는 다음을 수행합니다.
- Python 소스 및 배포 구조 회귀 테스트
- Windows .NET Framework C# 컴파일
- 실행 파일 생성 확인
- ZIP 단일 최상위 폴더 및 실행 파일/내부자료 경로 검사
- 검증된 배포 ZIP artifact 업로드

자동 검증은 실제 Windows PC에서의 G HUB 프로세스 초기화, 장치 연결, 프로필 적용 및 Lua 매크로 작동 실험을 대체하지 않습니다.

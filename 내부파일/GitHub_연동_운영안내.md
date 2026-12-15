# GitHub 연결 및 전송 운영 안내

## 현재 연결 방식
- 이 저장소는 ChatGPT에 연결된 GitHub 계정 `myeong4309-prog`를 통해 파일 단위로 업데이트할 수 있습니다.
- 전송 순서는 파일별 Git Blob 생성 → Tree 구성 → Commit 생성 → `main` 브랜치 갱신입니다.
- 이 작업 방식은 Windows PC에 Git 또는 GitHub CLI를 설치할 필요가 없습니다.
- 채팅에 Personal Access Token을 입력할 필요도 없습니다. 연결된 GitHub 계정을 사용합니다.

## 보안
- 채팅에 노출된 Personal Access Token은 즉시 폐기하고 새 토큰을 채팅에 공유하지 마세요.
- 저장소에 토큰, 비밀번호, 개인 인증정보를 커밋하지 않습니다.
- Windows 프로그램 자체에서 GitHub Actions를 직접 실행하도록 별도 기능을 추가할 경우에는 Lua Hub 방식처럼 PAT를 앱 화면에서 한 번 등록하고 Windows DPAPI로 암호화 저장해야 합니다. ChatGPT의 연결 계정 인증을 Windows 프로그램에 복사할 수는 없습니다.

## Windows 빌드
- `.github/workflows/ci.yml`은 저장소의 실제 소스를 직접 테스트하고 Windows 실행 파일을 빌드합니다.
- 빌드 결과는 GitHub Actions의 `GHubOneClick-windows` 아티팩트로 제공됩니다.
- 현재 저장소의 원본 폴더 구조를 유지하며, 소스 ZIP을 별도로 저장소 루트에 올릴 필요가 없습니다.

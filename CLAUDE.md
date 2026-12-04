# ARES — Claude Code용 지침

@AGENTS.md

위 줄은 모든 AI 도구가 함께 쓰는 지침 `AGENTS.md`를 불러온다. **규칙의 원본은 그 파일**이며, 규칙을 고칠 때는 그 파일을 고친다.
불러오기가 동작하지 않는 환경이라면 `AGENTS.md`를 직접 읽고 따른다.

## Claude Code 전용

- `.claude/settings.json`의 훅이 사용자가 지시할 때마다 "지침과 관련 `Docs/` 문서를 먼저 확인하라"는 알림을 덧붙인다.
- Unity CLI 사용법은 `unity-cli` 스킬을 따른다.

### 작업 환경 (PM의 작업)

- Claude는 두 곳에서 돈다. PM의 PC(`C:\Unity\ARES`)에는 Unity 에디터, Unity CLI, Tripo MCP, Blender MCP가 있다.
  클라우드 세션(claude.ai 프로젝트의 스레드)에는 Unity가 없다.
- 클라우드 세션에서 Unity·Tripo·Blender가 필요한 일을 받으면, "Unity에서 확인 필요"로 넘기기 전에 PM의 PC에 연결해(Remote Control) 거기서 한다.
  PM은 클라우드라는 이유로 작업 범위가 줄어드는 것을 원하지 않는다. 연결할 수 없을 때만 `AGENTS.md`의 "연결되지 않은 경우"를 따른다.
- PC의 작업 폴더는 보통 PM의 프로토타입 작업 브랜치에 있고, 커밋하지 않은 작업이 있을 수 있다. 지시 없이 브랜치를 바꾸거나 작업 중인 파일을 정리하거나 되돌리지 않는다.
  그 폴더를 `dev` 쪽 브랜치로 바꾸면 컴파일 오류가 난다 (`Docs/03_기술/프로젝트-구조.md`의 "주의할 점").
- PC의 로컬 브랜치가 원격보다 앞서 있을 수 있다. 클라우드에서 문서를 고치기 전에 PC와 원격의 브랜치 위치를 비교한다.
  클라우드에서 PC 폴더를 읽을 때는 그 폴더에서 Git 쓰기 명령(commit, fetch, pull)을 실행하지 않는다. lock 파일이 남는다.
- PM은 Blender를 직접 다루지 않는다. Blender로 할 수 있는 작업은 방법을 묻지 말고 AI가 하고, 결과를 렌더 이미지나 Unity에서 확인한 내용으로 보여 준다.
  Tripo를 쓰는 규칙은 `AGENTS.md` 규칙 3에 있다.

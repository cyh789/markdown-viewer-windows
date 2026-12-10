# markdown-viewer-windows

Windows x64용 읽기 전용 Markdown 뷰어입니다. 한국어 UI와 WPF 문서 표시를 사용하며 인터넷 연결 없이 실행합니다.

## 실행

**현재 GitHub에는 소스 코드만 배포되어 있어 처음 사용하려면 Windows x64에서 직접 빌드해야 합니다.** 저장소를 클론하거나 **Code → Download ZIP**으로 내려받아 압축을 푼 뒤, `build.ps1`이 있는 폴더에서 PowerShell을 열고 아래 명령을 차례로 실행하세요. 첫 빌드에는 .NET SDK와 패키지를 내려받을 인터넷 연결이 필요합니다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\dist\MarkdownViewer.exe
```

이후에는 `dist/MarkdownViewer.exe`를 바로 실행하면 됩니다.

앱의 **파일 열기**에서 `.md` 또는 `.markdown` 파일을 선택하세요. 여러 파일을 선택하거나 창으로 함께 끌어다 놓으면 문서마다 탭이 열립니다. `dist/samples/시작하기.md`로 기능을 확인할 수 있습니다.

```powershell
.\dist\MarkdownViewer.exe "C:\문서\읽을 파일.md"
```

개발 도구나 .NET을 별도로 설치하지 않아도 실행할 수 있도록 런타임을 포함했습니다. 단일 EXE는 첫 실행 시 Windows 임시 폴더에 필요한 네이티브 구성 요소를 자동으로 풉니다. 프로그램의 원본 문서와 이미지 파일은 수정하지 않습니다.

## 사용법

| 기능 | 사용 방법 |
| --- | --- |
| 파일 열기 | 파일 열기 / Ctrl+O / 드래그 앤 드롭 |
| 다음 탭 / 이전 탭 | Ctrl+Tab / Ctrl+Shift+Tab |
| 현재 탭 닫기 | Ctrl+W |
| 새로고침 | F5 — 다른 편집기에서 변경한 내용 다시 읽기 |
| 목차 | 제목 클릭으로 이동, 화살표로 하위 제목 접기·펼치기, Ctrl+B로 목차 표시·숨기기 |
| 검색 | Ctrl+F → 검색어 입력 → Enter 또는 다음 버튼 |
| 이전 검색 결과 | Shift+Enter 또는 이전 버튼 |
| 다음/이전 검색 결과 | F3 / Shift+F3 |
| 검색 닫기 | Esc |
| 복사 | 본문 선택 후 Ctrl+C |
| 글자 크기 | A− / A+ (70%~180%) |
| 테마 | 어두운 테마 / 밝은 테마 |

파일 열기에 실패하면 기존 문서를 유지하고 화면에 오류를 표시합니다. UTF-8을 우선 사용하고 UTF BOM을 인식하며, BOM 없는 UTF-8 읽기에 실패하면 CP949를 시도합니다.

## .md 더블클릭으로 열기

EXE를 계속 사용할 위치에 둔 뒤 `.md` 파일을 오른쪽 클릭 → **연결 프로그램** → **다른 앱 선택** → **PC에서 앱 선택**에서 `MarkdownViewer.exe`를 선택합니다. 항상 이 앱으로 열기를 설정하면 이후 더블클릭으로 열립니다. `.markdown`도 같은 방법으로 연결할 수 있습니다.

## 지원 범위

제목, 강조, 취소선, 목록과 읽기 전용 체크박스, 인용문, 표, 코드 블록, 링크, 로컬 PNG/JPEG/GIF/BMP 이미지가 표시됩니다. GIF는 정지 이미지로 표시합니다. 이미지 경로는 문서 폴더를 기준으로 해석합니다. 목차 ID는 GitHub 방식으로 생성합니다.

Mermaid 코드 블록은 로컬 렌더러가 준비되어 있으면 다이어그램으로 표시합니다. 이 기능에는 Node.js와 `%LOCALAPPDATA%\MarkdownViewer\mermaid` 아래의 Mermaid·Puppeteer 패키지 및 브라우저 캐시가 필요합니다. 일반 Markdown 문서는 별도 렌더러 없이 읽을 수 있습니다.

HTML과 수식은 원문으로 표시합니다. 웹 링크는 사용자가 클릭할 때 기본 브라우저로 엽니다. 원격 이미지와 네트워크 공유 경로, 스크립트 및 실행 파일 링크는 열지 않습니다. 편집, 구문 색상 강조, PDF 내보내기, 설정 저장은 이번 버전에 포함하지 않습니다.

## 개발 및 빌드

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

스크립트가 프로젝트 내부 `.tools/dotnet`의 .NET 10 SDK를 사용합니다. SDK가 없으면 공식 설치 스크립트로 준비합니다. 소스 빌드 → STA 테스트 실행 → 자체 포함 Windows x64 단일 EXE 게시를 진행합니다. 최초 빌드에는 SDK와 NuGet 패키지 다운로드를 위한 인터넷 연결이 필요합니다.

소스는 `src/`, 자동 테스트는 `tests/`, 샘플은 `samples/`, 테스트 결과와 화면 이미지는 `artifacts/`, 배포본은 `dist/`에 있습니다. 의존성은 `src/packages.lock.json`에 기록됩니다.

배포된 EXE까지 검증하려면 `build.ps1 -SmokeTests`를 사용합니다. 이 검증은 테스트 창을 열고 마우스를 자동으로 움직여 실제 파일 드롭을 수행한 뒤 창을 닫고 커서 위치를 복원합니다. 실행 인수, 검색, 새로고침, 밝은/어두운 테마도 확인하며 결과를 `artifacts/packaged-smoke-results.txt`에 기록합니다.

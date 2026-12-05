# 구현 및 검증 결과

검증일: 2026-09-18. 빌드: .NET SDK 10.0.401, Release, Windows x64.

## 배포 결과

- `dist/MarkdownViewer.exe`: 런타임을 포함한 단일 실행 파일, 140,248,875 bytes.
- SHA-256: `25C48257537F15F2DB1A38B8ED3EFC9F0DCB43926740C7A35BE3BEB869734863`
- `dist/README.md`, 샘플 문서 2개, 로컬 이미지, 의존성 고지와 전체 라이선스 포함.
- 소스, SDK, NuGet 캐시, 테스트 자료와 배포 결과는 이 프로젝트 폴더 아래에 보관.

## 자동 검증: 45개 통과

`artifacts/test-results.txt`에 항목별 결과가 있습니다.

- UTF-8, UTF BOM, CP949, 빈 문서, 한글·공백 경로.
- 상대 경로, 파일 URI, 내부 제목 링크, 중복 제목 ID, 다른 Markdown 문서 이동.
- 제목, 강조, 취소선, 중첩/순서 목록, 체크박스, 인용, 표와 열 정렬, 코드, HTML/Mermaid/수식 원문.
- 로컬 이미지, 없는 이미지의 대체 문구, 이미지 파일 핸들 해제.
- 서식 경계를 넘는 검색, 대소문자를 구분하지 않는 검색, 검색 결과 선택.
- 없는 파일과 잘못된 확장자의 파일을 열 때 기존 문서 유지.
- 본문 영역의 파일 드롭 이벤트, 글자 크기, 밝은/어두운 테마.
- 열기·검색·테마 변경 전후 원본 파일의 SHA-256 일치.

## 배포 EXE 검증: 6개 통과

`artifacts/packaged-smoke-results.txt`에 결과가 있습니다. 테스트 대상은 `dist/MarkdownViewer.exe`를 별도로 실행한 프로세스입니다.

1. 유효하지 않은 `DOTNET_ROOT` 환경에서도 자체 포함 EXE 시작 및 실행 인수의 문서 열기.
2. 실제 UI 버튼을 통한 어두운 테마 전환.
3. 실제 검색 입력란과 버튼으로 문서 내 검색 결과 선택.
4. 실제 마우스 입력과 Windows OLE 드래그 앤 드롭으로 본문 영역에 새 파일 열기.
5. 외부에서 파일 변경 후 새로고침하여 새 텍스트 검색.
6. 밝은 테마 복원.

검증 후 테스트 창과 배포본 프로세스는 닫았습니다. 화면 캡처는 `artifacts/viewer-light.png`, `viewer-dark.png`, `packaged-light.png`, `packaged-dark.png`에 있습니다.

## 재현

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -SmokeTests
```

빌드 → 자동 검증 → 자체 포함 EXE 게시 → 실제 배포본 UI 검증 순서입니다. 실제 UI 검증 중에는 마우스가 자동으로 움직입니다. 지원 범위와 단축키, 파일 연결 방법은 README를 참고하세요.

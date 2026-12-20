# StudioTagBrowser

[English](README.md) · [简体中文](README.zh-CN.md) · [日本語](README.ja.md) · **한국어**

**코이카츠 CharaStudio 아이템 브라우저**　·　[다운로드 1.0.0](../../releases/latest)　·　[사용 설명서](Manuals/한국어.txt)　·　[GPL-3.0](LICENSE)

> **기본 빌드 및 테스트 환경은 KK입니다. KKS는 실험적으로 지원하며 호환성을 보장하지 않습니다.** 코이카츠 선샤인에서는 KKS 버전과 KKSAPI, KKS BepisPlugins를 사용하세요. 두 버전을 함께 설치하지 마세요. KK용 공유 데이터는 KKS에서 일치하는 아이템에만 적용됩니다.

분류, 제작자 또는 MOD를 기준으로 소품을 찾고 미리 본 뒤 장면에 배치할 수 있습니다. 자주 쓰는 아이템은 직접 만든 분류에 모아 두세요. 탐색과 검색은 오프라인에서도 작동합니다.

![가구 분류와 썸네일 목록](docs/screenshots/browse-ko.png)

## 주요 기능

- 원래 이름, 기존 번역명, 별칭, 태그로 검색할 수 있습니다. 공백으로 검색어를 조합하고 `-`로 특정 단어를 제외하세요.
- 즐겨찾기 등록, 태그 일괄 편집, 신규 및 변경 아이템 확인을 지원합니다.
- PC에서 썸네일을 생성하고 큰 이미지로 세부 사항을 확인할 수 있습니다. 지원되는 모델은 3D로 회전해 볼 수 있습니다.
- 한국어, 영어, 중국어 간체, 일본어 인터페이스를 지원합니다. 언어를 바꿔도 아이템 이름은 유지됩니다.

**공유 태그 데이터 57,315건**이 포함되어 있습니다. 실제 적용 범위는 설치한 아이템에 따라 다릅니다. AI로 작성한 일부 태그는 직접 수정할 수 있습니다. 선택 기능인 태그 관리자는 로컬 및 클라우드 모델을 지원합니다. 클라우드 작업을 시작하기 전에 전송 범위를 확인하세요.

## 설치

1. [BepInEx 5](https://github.com/BepInEx/BepInEx), [KKAPI / KKSAPI](https://github.com/IllusionMods/IllusionModdingAPI), [KK / KKS BepisPlugins](https://github.com/IllusionMods/BepisPlugins)를 설치하세요. Sideloader와 SharpZipLib도 필요합니다.
2. 스튜디오를 종료하고 **KK** `StudioTagBrowser_KK_v1.0.0.zip` / **KKS** `StudioTagBrowser_KKS_v1.0.0.zip`을 푼 뒤 `BepInEx` 폴더를 게임 설치 폴더에 병합하세요.
3. CharaStudio를 실행한 뒤 **Ctrl+B** 또는 TAG 아이콘으로 엽니다. 상단의 「中文」을 눌러 한국어로 변경하세요. 태그 관리자는 별도로 언어를 설정합니다.

게임, MOD, 필수 플러그인 및 추가 썸네일 모음은 포함되지 않습니다. 기존 이미지가 있으면 사용할 수 있습니다. 직접 빌드하려면 필수 구성 요소를 설치한 Windows 환경에서 게임 경로를 지정해 `.\build.ps1 -Target KK -Game "D:\Koikatu"` / `.\build.ps1 -Target KKS -Game "D:\KKS"`를 실행하세요.

## 조작법

**Ctrl+F**로 검색창에 이동하고 **Ctrl+클릭**으로 필터를 조합하세요. 아이템을 더블 클릭하면 장면에 배치되고 우클릭하면 메뉴가 열립니다. 분류에 끌어 놓으면 태그가 추가됩니다.

## 스튜디오 화면

기본 아이템 썸네일을 설치한 환경에서 촬영했습니다. 이미지를 클릭하면 원본 크기로 볼 수 있습니다.

**아이템 상세 정보와 분류**

![아이템 상세 정보와 분류](docs/screenshots/details-ko.png)

| 필요할 때 생성하는 고해상도 미리보기 | 마우스로 조작하는 3D 뷰어 |
| --- | --- |
| ![필요할 때 생성하는 고해상도 미리보기](docs/screenshots/hd-ko.png) | ![마우스로 조작하는 3D 뷰어](docs/screenshots/model-ko.png) |

## 감사의 글

[QuickAccessBox](https://github.com/ManlyMarco/QuickAccessBox)의 제작자 **ManlyMarco** 님께 특별히 감사드립니다. 이 프로젝트는 QuickAccessBox의 검색 설계를 참고했으며 로컬 번역 캐시와 썸네일 파일명 규칙을 지원합니다. QuickAccessBox 설치는 선택 사항입니다.

BepInEx, KKAPI, BepisPlugins 개발팀과 MOD 제작자, 번역자, 테스터 여러분께 감사드립니다. [제3자 고지](THIRD_PARTY_NOTICES.md)

## 라이선스

프로젝트 코드는 [GNU GPL 버전 3](LICENSE)(GPL-3.0-only)을 따릅니다. 제3자 자료의 권리는 각 권리자에게 있습니다.

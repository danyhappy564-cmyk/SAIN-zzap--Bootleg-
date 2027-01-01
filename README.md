<p align="center">
  <a href="README.md"><img alt="한국어 (현재 문서)" src="https://img.shields.io/badge/%ED%95%9C%EA%B5%AD%EC%96%B4-%ED%98%84%EC%9E%AC%20%EB%AC%B8%EC%84%9C-1f6feb?style=for-the-badge"></a>
  <a href="README.en.md"><img alt="English" src="https://img.shields.io/badge/English-Read%20in%20English-6e7681?style=for-the-badge"></a>
</p>

<p align="center">
  <a href="https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/"><img src="site/img/og.jpg" alt="SAIN zzap 소개 사이트" width="820"></a>
</p>

<h2 align="center">📖 <a href="https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/">설명은 전부 소개 사이트에 있습니다 →</a></h2>
<p align="center">전술 · 문 끼임 수정 · 설정 화면 · 프리셋 · 같이 쓰는 모드 · 제보 방법을 GIF와 함께 한 페이지에 정리했습니다.</p>

<p align="center">
  <a href="https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/"><img alt="소개 사이트 열기" src="https://img.shields.io/badge/%EC%86%8C%EA%B0%9C%20%EC%82%AC%EC%9D%B4%ED%8A%B8-%EC%97%B4%EA%B8%B0-f5c518?style=for-the-badge"></a>
  <a href="https://github.com/danyhappy564-cmyk/SAIN-zzap--Bootleg-/releases/latest"><img alt="최신 버전 받기" src="https://img.shields.io/badge/%EC%B5%9C%EC%8B%A0%20%EB%B2%84%EC%A0%84-%EB%B0%9B%EA%B8%B0-2ea043?style=for-the-badge&logo=github&logoColor=white"></a>
</p>

---

### ⚠️ IMPORTANT NOTICE / DISCLAIMER

- **Original Author:** Solarint
- **Original Repository:** SAIN - Solarint's AI Modifications
- **Original Link:** https://github.com/Solarint/SAIN
- **License:** See upstream repository
- **This Port By:** R_F (danyhappy564-cmyk) — unofficial, AI-assisted port. Not affiliated with or endorsed by the original author.

1. **Reflection & Take-Downs:** I deeply reflect on the ECOT incident. As an AI-assisted "vibe coder," I will immediately delete files if the original authors ask.
2. **No Re-Distribution:** These ported builds are unverified, temporary fixes. Please do NOT re-upload or share them anywhere else.
3. **Do Not Pester Original Authors:** Never report bugs or pester original modders regarding issues from my unofficial ports.
4. **Full Credit & Respect:** I will always credit original creators on GitHub and prioritize their decisions above all else.
5. **Support Original Creators:** Instead of using my ports, please visit the original authors' Forge pages to leave kind words or tips.

---

## 변경 이력

전체 변경 이력 326개는 [`changelog/`](changelog/) 폴더에 10개씩 나눠 있습니다 (번호가 클수록 최신, 최신 파일: [`CHANGELOG-033.md`](changelog/CHANGELOG-033.md)). 릴리즈별 요약은 [Releases](../../releases).

## SAIN zzap

**원작자 · 원본 (저작권 표시)**
- **Solarint** — SAIN (Solarint's AI Modifications) · https://github.com/Solarint/SAIN
- 4.x 유지보수: **ArchangelWTF** · https://github.com/ArchangelWTF/SAIN
- 가져오거나 참고한 것:
  - **bmpq (tarkin)** — doordash · https://github.com/bmpq/spt-doordash · Forge https://sp-mod.com/mod/2214/doordash (MIT — Forge 모드 페이지 표기, 저장소에는 라이선스 파일 없음)
  - **maschine34675** — DualSideDoorBreach 2.0.2 · https://github.com/maschine34675/DualSideDoorBreach (MIT, Copyright (c) 2026 maschine34675)
  - **Chazut** — ORBIT · https://github.com/Chazut/ORBIT (MIT) — 문 끼임 대응 3가지(문 상태 워치독, 문 근처 감속 0.25배, 수평 위치로 정지 감지)를 ORBIT 코드를 보고 SAIN 구조에 맞게 다시 짜서 넣었고, 그 뒤 게임에서 나온 문제에 맞춰 고쳐 씀(워치독 1.2초·맵 전체 문 감시, 급한 이동은 닫힌 문만 1.5m부터 감속 등 — 자세한 경과와 지금 상태는 [`changelog/FIXES.md` 16번](changelog/FIXES.md)). zzap 프리셋의 성격 분포·탈출 설정은 ORBIT 권장값
  - **Chazut** — COMET · https://github.com/Chazut/COMET (MIT, Copyright (c) 2026 Chazut) — COMET 1.2.0이 zzap을 바탕으로 찾아 고친 것과 분대 전술(건물 포위·반복 피킹 대기·보스 호위 경계·수류탄 견제·떨어뜨린 탄창 줍기)을 다시 zzap으로 가져옴(작성자 허락 받음, 봇 발소리 걸음별 거리 등). Remake8.2에서 COMET 1.3.0의 5가지를 더 가져옴: 싸움이 불리해지면 성격별 후퇴·피할 만한 교전 피하기, 안 보이는 80m+ 저격에 맞으면 3초 엄폐, 실내에선 볼트액션 대신 돌격소총, 같은 부위 응급처치 반복 멈춤·지혈대 교체, 움직이지 않는 수색 접촉 놓기(부상 조건은 뺌). 목록은 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)
  - **liquidwarp** — SPT-SAIN · https://github.com/liquidwarp/SPT-SAIN (SAIN 포크, SAIN과 같은 MIT) — 원래 SAIN 코드의 결함 고침 13개(경로 시야 광선이 1m만 검사, 수류탄 떨어질 자리 예측 광선 방향, 적 활성 확인 대상, 경로 캐시, 반동·자세·기울이기가 프레임에 따라 빨라지고 느려지던 것, 게임이 시작한 수술 넘겨받기, 죽은 봇의 무기 고르기, 늦게 활성화된 무리의 적대 판정, 멈춘 재장전, 엄폐↔후퇴 재시작, 걸을 수 없는 경로 다시 찾기, 수색 끝내기, 목격 보고 통신 거리, 목록은 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md))
  - **Chazut · Fums · ArchangelWTF** — SAIN 5.0 RC2 · RC3 · RC4 · RC5.2 · https://github.com/ArchangelWTF/SAIN/tree/feat/SAIN-5 · RC5.2 https://github.com/Chazut/SAIN (MIT) — 적 발견 시간, 안 먹던 설정, 시야 광선, 엄폐·재장전·치료, 문짝 끼임 고침과 침착한 첫 발, 재장전 끊기, 건물 포위·분대 역할 고침, RC4의 조준·치료·수류탄 고침과 옆으로 비켜 쏘기, RC5.2의 사격 계산·수색·치료 고침과 분대원 엄호·먼 거리 옆걸음를 zzap에 맞게 다시 짜서 가져옴(**Fums** https://github.com/MrFums 의 SPT 5.0 이식판이 직접 고친 것 포함). RC2가 감사 인사를 남긴 **ODT**(프레임에 따라 달라지던 동작의 원인), **liquidwarp**(고침 제공)의 작업이 들어 있음
  - **DrakiaXYZ** — BigBrain · https://github.com/DrakiaXYZ/SPT-BigBrain (MIT, Copyright (c) 2023-2026 DrakiaXYZ) — 공식 5.0판(2.0.0)을 [따로 설치](https://sp-mod.com/mod/902/bigbrain). 정전 연구소의 길 지도 파일 하나도 DrakiaXYZ의 것([출처](https://github.com/DrakiaXYZ/SPT-Waypoints), MIT)
  - **Sage** — Advanced Movement · https://github.com/SageSPT/Advanced-Movement (All Rights Reserved) — **선택 연동만**: 이 모드가 따로 설치되어 있으면 봇이 그 모드의 슬라이딩·다이빙 몸 동작을 씁니다. 작성자에게 수정·병합 없이 선택 연동(soft dependency)으로만 쓰는 것을 허락받았고, 그 모드의 코드·파일은 복사·수정·동봉하지 않습니다.
  - **harmony** — TwitchPlayers · https://github.com/harmonyzt/TwitchPlayers · Forge https://sp-mod.com/mod/1895/sain-twitch-players (MIT — Forge 모드 페이지 표기, 저장소에는 라이선스 파일 없음) — zzap 프리셋의 사격·조준·반응 값은 TwitchPlayers(하드코어) 프리셋 값

SAIN(EFT 봇 AI를 통째로 바꾸는 모드)의 비공식 포크입니다. ① 봇이 **문 앞에서 끼는 버그**를 고치고, ② 고인물 플레이를 흉내 낸 **전술 행동**을 더하고, ③ 바로 쓰는 **zzap 프리셋**을 넣었습니다.

**SPT 5.0 전용**(Rebuild 1.0.0부터, SPT 4.1은 [Remake8.2](../../releases/tag/remake8.2)) · 상류 **SAIN v4.5.1** 기준 · 필수 모드 [**BigBrain 2.0.0**](https://sp-mod.com/mod/902/bigbrain)은 따로 설치 · 권장 [**Pathing Fixes**](https://github.com/MrFums/PathingFixes-SPT5/releases/latest)(Fums, 따로 설치 — 봇이 갈 수 있는 방과 문이 늘어남) · 선택 **Advanced Movement**(Sage, 따로 설치 — 깔려 있으면 봇도 슬라이딩·다이빙)

## 설치 / 업데이트

**받는 곳**

| 모드 | 만든 사람 | 링크 |
|---|---|---|
| SAIN ZZAP | R_F (원작 Solarint) | [최신 릴리즈](../../releases/latest) |
| BigBrain 2.0.0 (필수) | DrakiaXYZ | [받기](https://sp-mod.com/mod/902/bigbrain) |
| Pathing Fixes (권장) | Fums | [받기](https://github.com/MrFums/PathingFixes-SPT5/releases/latest) |

[릴리즈](../../releases/latest)의 `SAIN.REBUILD.<버전>.7z` 하나에 클라 모드(`BepInEx`), 서버 모드(`SPT_Runtime`)가 같이 들어 있습니다. 1.0.0을 쓰던 폴더라면 `BepInEx/plugins`의 `DrakiaXYZ-BigBrain`과 `DrakiaXYZ-Waypoints` 폴더를 먼저 지워 주세요.

**BigBrain은 들어 있지 않습니다.** 공식 5.0판이 나왔으므로 [BigBrain 2.0.0](https://sp-mod.com/mod/902/bigbrain)을 먼저 설치해 주세요. 공식판은 파일 자리가 달라 1.0.0에 들어 있던 것을 덮어쓰지 않습니다. 1.0.0은 공식 BigBrain 2.0.0과 함께 켜지지 않으니 SAIN도 1.0.1 이상으로 같이 올리셔야 합니다.

**SPT 4.1의 Remake에서 넘어올 때:** 4.1 파일을 5.0 폴더에 복사하지 말고 새로 설치한 뒤, 직접 만든 프리셋과 내 설정 슬롯만 옮깁니다. 전에는 안 먹던 설정(시야 거리·조준 시간·탄 퍼짐·소리 반응)이 이제 적용되니 옮긴 프리셋의 그 값을 한 번 확인해 주세요.

**새로 설치 (권장):**
1. 직접 만든 프리셋이 있으면 그 파일만 따로 복사해 둡니다(`SPT_Runtime/user/mods/Solarint-SAIN-ServerMod/Presets/`). 이름에 `[Modified]`가 붙은 파일과 내 설정 슬롯 `ClientData/botSettingsSlots.json`도 챙깁니다.
2. 이전 SAIN(원본이든 이 포크든) 두 폴더를 통째로 지웁니다: `BepInEx/plugins/SAIN/`, `SPT_Runtime/user/mods/Solarint-SAIN-ServerMod/`
3. **`BepInEx/config/SAIN-zzap/`는 지우지 마세요** — 플레이어 적응·학습 기록이 들어 있습니다.
4. 새 7z를 SPT 폴더(`EscapeFromTarkov.exe`가 있는 곳)에 풀고, 1번에서 챙긴 파일을 다시 넣습니다.
5. 처음 실행하면 `zzap` 프리셋이 한 번 자동으로 선택됩니다. 그다음부터는 F6에서 고른 프리셋이 유지됩니다.

## 버그·렉 제보

`BepInEx/LogOutput.log`를 꼭 같이 보내 주세요. 레이드 일지·진단 로그·장면 표시(F8)를 켜는 법은 [사이트의 제보 절](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#report)에 있습니다.
**이 포크의 문제는 원작자(Solarint / ArchangelWTF / DrakiaXYZ / rootdarkarchon)에게 제보하지 마세요.**

## 더 보기

- [소개 사이트](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/) — [전술](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#tactics) · [문 수정](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#doors) · [설정 화면](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#settings) · [프리셋](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#presets) · [같이 쓰는 모드](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#compat) · [최적화·안전](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#perf) · [검증 방식](https://danyhappy564-cmyk.github.io/SAIN-zzap--Bootleg-/#verify)
- [릴리즈 노트](../../releases) — 버전별 바뀐 점
- [상세 문서](docs/DETAILS.md) — 기능 표·시뮬레이션 랩·빌드 방법 등 예전 README 전체
- [문 끼임 수정 상세](changelog/FIXES.md)

## 라이선스

원작 Solarint의 라이선스를 따릅니다.
봇 몸통박치기(`SAIN/Classes/Bot/Doors/BotDoorBreacher.cs`)에는 doordash(bmpq, MIT)와 DualSideDoorBreach(maschine34675, MIT — Copyright (c) 2026 maschine34675)의 코드가,
문 처리(`DoorOpener.cs`·`BotPathData.cs`)에는 ORBIT(Chazut, MIT)을 본뜬 코드가, 청각·탄창·엄폐·빛 감지 고침 일부와 분대 전술 일부에는 COMET(Chazut, MIT)의 코드가, 원래 SAIN 코드의 결함 고침 13개에는 liquidwarp(SAIN 포크, MIT)의 코드가, Rebuild 1.0.0의 고침에는 SAIN 5.0 RC2(Chazut · ArchangelWTF, MIT)의 코드가, zzap 프리셋에는 TwitchPlayers(harmony, MIT)의 값이 들어 있습니다.
봇 슬라이딩·다이빙은 Advanced Movement(Sage, All Rights Reserved)가 설치되어 있을 때만 그 모드의 몸 동작을 불러 쓰며, 그 모드의 코드·파일은 이 저장소와 배포 파일에 들어 있지 않습니다.
허가 문구 전문과 출처는 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)에 있습니다.

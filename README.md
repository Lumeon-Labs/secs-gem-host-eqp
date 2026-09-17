# SECS/GEM Host + Equipment Simulator

一套以 **C# / .NET 8** 自實作的 SECS/GEM 設備與主機模擬器，涵蓋 **HSMS（SEMI E37）/ SECS-II（SEMI E5）/ GEM（SEMI E30）** 三層，可在本機以**真實 TCP 連線**互相對接，並提供 **headless 場景驗證**與 **Web 即時觀測介面**。

> A self-implemented SECS/GEM equipment & host simulator (.NET 8). HSMS + SECS-II + GEM over real localhost TCP, with a headless scenario verifier and a Blazor live-trace UI.

## 功能

- **HSMS（E37）**：連線狀態機（NotConnected→Connected→Selected）、Active/Passive、Select/Deselect/Linktest/Separate/Reject、T3–T8 計時器
- **SECS-II（E5）**：全格式碼編解碼（L/B/Boolean/A/I1-8/U1-8/F4/F8），支援多元素陣列、畸形輸入防護
- **GEM（E30）**：通訊/控制狀態、SVID/ECID/DVID/CEID/報表/警報、報表定義鏈→事件報表、遠端命令、S9 錯誤、S10 終端
- **訊息涵蓋**：S1 / S2 / S5 / S6 / S9 / S10 共 ~25 對 SxFy
- **驗證**：單元測試（codec/狀態機）+ 真實 TCP loopback 整合測試 + JSON 場景驗證器（HTML 報告）
- **介面**：Blazor Server 即時訊息追蹤（Hex + SxFy）、狀態指示、一鍵驅動 GEM 對話

## 快速開始

```bash
dotnet build SecsGemSimulator.sln       # 建置
dotnet test                              # 全部測試（含真實 TCP loopback）

# Web 觀測介面
dotnet run --project src/SecsGem.Web --urls http://localhost:5186

# headless 場景驗證（輸出 HTML 報告，CI 友善結束碼）
dotnet run --project src/SecsGem.Verify -- --scenarios scenarios --report docs/verify-report.html
```

詳見 [docs/usage.html](docs/usage.html)（使用說明）與 [docs/intro.html](docs/intro.html)（介紹與架構）。

## 專案結構

```
src/SecsGem.Core/        協定引擎（Hsms / Secs2 / Messages / Session / Gem）
src/SecsGem.Scenarios/   場景 schema + 斷言引擎 + HTML 報告
src/SecsGem.Verify/      headless 驗證 CLI
src/SecsGem.Web/         Blazor Server 觀測介面
tests/                   單元 + 整合（真 TCP loopback）測試
scenarios/               場景 JSON 範例
docs/                    使用說明 / 介紹 / 驗證報告 / 審核帳本
```

## 要把 SECS/GEM 接到你的設備？

這個模擬器是我理解協定的方式，也是我接案時的驗證工具。需要這些協助可以找我：

- 設備端 SECS/GEM 對接、驗收前健檢、既有實作除錯
- 時計諮詢 NT$2,500／小時（2 小時起、遠端），或專案報價

聯絡：<https://mars-industrial.pages.dev/#contact> ・ LINE 官方帳號 [@935pczdn](https://line.me/R/ti/p/@935pczdn)

想系統性學這套協定：[SECS/GEM 實戰手冊（預購中）](https://mars-industrial.pages.dev/secs-gem-handbook/)

## License

MIT © 2026 Mars · https://mars-industrial.pages.dev

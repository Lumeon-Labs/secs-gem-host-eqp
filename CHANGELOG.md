# Changelog

## [1.0.0] — 2026-06-17

首版。全新自實作的 SECS/GEM Host + Equipment 模擬器（.NET 8）。

### 新增
- **HSMS（SEMI E37）**：純狀態機 + `Channel` 單一 reader 事件迴圈、Active/Passive TCP 策略、Select/Deselect/Linktest/Separate/Reject、T5/T6/T7/T8 計時器。
- **SECS-II（SEMI E5）**：全格式碼編解碼，支援多元素數值陣列、巢狀 list、1/2/3-byte 長度欄位、畸形輸入防護。
- **Session 交易層**：T3 reply 對應、`SendAndWait`/`Reply`、primary/secondary 事件。
- **GEM（SEMI E30）**：EquipmentModel + 設備端 handler（S1/S2/S5/S6/S9/S10）+ 主機端 handler（自動 ack S6F11/S5F1/S10F1）；通訊/控制狀態、報表定義鏈→事件報表、警報、遠端命令。
- **場景驗證**：JSON 場景 schema（SML-JSON）+ 斷言引擎 + headless CLI（真實 TCP loopback、HTML 報告、CI 結束碼）。
- **Web UI**：Blazor Server 即時訊息追蹤、狀態指示、一鍵驅動 GEM 對話。
- **測試**：9 單元 + 14 整合（真實 TCP loopback），跑兩回合穩定。
- **文件**：使用說明、介紹/架構（繁中 HTML）、50 輪多代理審核帳本。

### 整合過程攔下的並發/協定缺陷
- HSMS 連線：receive loop 早於 `TcpConnected` 入列導致 Select.req 在 NotConnected 被丟棄 → 修正事件入列順序。
- Blazor 同步情境：事件迴圈捕捉 UI SynchronizationContext 造成飢餓 → 改於 threadpool 執行。
- T8 計時器：對「等待下一個訊息」的閒置期誤判逾時而斷線 → T8 僅套用於訊息進行中。
- Web 訊息追蹤：背景執行緒與渲染競態 → 加鎖 + 快照渲染。

using Xunit;

// 整合測試使用真實 TCP loopback 與時間相依逾時；平行執行會互相干擾（port/timing 競爭），
// 因此停用整個 assembly 的測試平行化，確保序列執行的穩定性。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

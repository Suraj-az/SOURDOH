namespace SOURDOH
{
    // What the pages need from the engine, with a switch for tests and screenshots
    static class Shim
    {
        internal static string TestHold;   // a pretended hold reason

        public static string HoldReason { get { return TestHold ?? Downloads.HoldReason; } }
        public static void BeginBatch() { Downloads.BeginBatch(); }
        public static void EndBatch() { Downloads.EndBatch(); }
        public static void StartNext(DlJob j) { Downloads.StartNext(j); }
        public static void StartNow(DlJob j) { TestHold = null; Downloads.StartNow(j); }
        public static HistoryItem FindUrl(string url) { return History.FindUrl(url); }
    }
}

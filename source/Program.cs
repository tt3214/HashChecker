using System;
using HashChecker.UI;
using WUH.Shared;

namespace HashChecker
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("Hash Checker", () => new MainForm(args));
    }
}

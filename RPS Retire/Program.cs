#nullable enable
using System;
using System.Text;
using System.Threading.Tasks;

namespace RPS {
    static class Program {
        static Task<int> Main(string[] args) {
            Console.OutputEncoding = Encoding.UTF8;
            return RetireCommand.RunAsync(args);
        }
    }
}

#if MCPHOST
using System;
using System.IO;
using System.Text;
namespace ChengDun {
    internal static class McpHost {
        public static int Main(string[] args) {
            if(args.Length!=0)return 2;
            try {
                var files=new InsightFiles(InsightFiles.Root);
                using(var reader=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true)))
                using(var writer=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"})
                    return LocalMcp.Run(reader,writer,(tool,app,days)=>Insights.Serve(files,tool,app,days));
            } catch {return 1;}
        }
    }
}
#endif

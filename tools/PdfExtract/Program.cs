using System;
using UglyToad.PdfPig;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: PdfExtract <path> [startPage] [endPage]");
            return 1;
        }
        var path = args[0];
        int start = args.Length >= 2 ? int.Parse(args[1]) : 1;
        int end = args.Length >= 3 ? int.Parse(args[2]) : start;

        using var doc = PdfDocument.Open(path);
        for (int i = start; i <= end && i <= doc.NumberOfPages; i++)
        {
            Console.WriteLine($"===== PAGE {i} =====");
            var page = doc.GetPage(i);
            Console.WriteLine(page.Text);
            Console.WriteLine();
        }
        return 0;
    }
}

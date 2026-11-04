// Zips a folder including the folder itself. The SDK image has neither zip nor python, the SDK has ZipFile.
using System.IO.Compression;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: dotnet run Zip.cs -- <folder> <zip>");
    return 1;
}

ZipFile.CreateFromDirectory(args[0], args[1], CompressionLevel.Optimal, includeBaseDirectory: true);
return 0;

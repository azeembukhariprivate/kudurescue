// Real drive images from another open-source project (dfvfs, Apache-2.0), downloaded once into samples-cache at a pinned
// commit and checked by SHA-256. Never commit them.
using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Kudurescue.Tests
{
    public static class Samples
    {
        /// <summary>dfvfs's test images.</summary>
        private const string Dfvfs = "https://raw.githubusercontent.com/log2timeline/dfvfs/4699b0cb7b5804e4176530b88b66af2e12b5f07f/test_data/";

        /// <summary>A Mac OS Extended drive made on a Mac (folders, files, a link, a resource fork).</summary>
        public static string HfsPlus => Get(Dfvfs + "hfsplus.raw", "03cfaa73e1bc61ee19d285252ae6919afc9990506ad1c2919249d1e11d289b08");
        /// <summary>An APFS drive made on a Mac.</summary>
        public static string Apfs => Get(Dfvfs + "apfs.raw", "e3e3adcbbf189403d892b013d6cba155f2e58e42ff5eb541ec681c37a91a3f29");
        /// <summary>A disk with a GPT partition table (two partitions).</summary>
        public static string Gpt => Get(Dfvfs + "gpt.raw", "d5337855c2662f54bc81a8068081e71a74b6313814f29d4c52d7b16e623d9b8c");

        /// <summary>Where the samples are kept.</summary>
        private static string Folder
        {
            get
            {
                var folder = Environment.GetEnvironmentVariable("KUDURESCUE_SAMPLES");
                if (string.IsNullOrEmpty(folder)) folder = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "samples-cache");
                Directory.CreateDirectory(folder);
                return Path.GetFullPath(folder);
            }
        }

        /// <summary>Downloads a sample once into samples-cache, checking its SHA-256.</summary>
        private static string Get(string url, string sha256)
        {
            var name = Uri.UnescapeDataString(url.Substring(url.LastIndexOf('/') + 1));
            var path = Path.Combine(Folder, name);
            if (File.Exists(path) && Hash(File.ReadAllBytes(path)) == sha256) return path;
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
            {
                var data = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                if (Hash(data) != sha256) throw new Exception($"Downloaded {name}, but it isn't the expected file.");
                File.WriteAllBytes(path, data);
            }
            return path;
        }

        /// <summary>A SHA-256 in lower-case hex.</summary>
        private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }
}

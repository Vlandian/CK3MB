using System;
using System.IO;
using System.Security.Cryptography;

namespace CK3Browser {
    internal static class ReleaseFiles {
        public static string PathFor(string name) { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name); }
        public static FileStream OpenVerified(string name, string expected) {
            var file = File.OpenRead(PathFor(name));
            try {
                using (var sha = SHA256.Create()) {
                    string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                    if (!String.Equals(expected, actual, StringComparison.Ordinal))
                        throw new InvalidDataException(name + ": контрольная сумма не совпадает с этой сборкой CK3MB.");
                }
                file.Position = 0;
                return file;
            } catch {
                file.Dispose();
                throw;
            }
        }
    }
}

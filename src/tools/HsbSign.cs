// HsbSign - signing tool for SQLBackupRestore updates (NOT shipped to users).
//   HsbSign keygen <folder>                 -> update-private.xml (keep secret!) + update-public.xml
//   HsbSign sign <file> <update-private.xml> -> <file>.sig (base64 RSA-3072 / SHA-256)
//   HsbSign verify <file> <update-public.xml>
using System;
using System.IO;
using System.Security.Cryptography;

static class HsbSign
{
    static int Main(string[] a)
    {
        try
        {
            if (a.Length == 2 && a[0] == "keygen")
            {
                Directory.CreateDirectory(a[1]);
                var priv = Path.Combine(a[1], "update-private.xml");
                if (File.Exists(priv)) { Console.Error.WriteLine("Kunci sudah ada: " + priv); return 2; }
                using (var rsa = new RSACryptoServiceProvider(3072))
                {
                    rsa.PersistKeyInCsp = false;
                    File.WriteAllText(priv, rsa.ToXmlString(true));
                    File.WriteAllText(Path.Combine(a[1], "update-public.xml"), rsa.ToXmlString(false));
                }
                Console.WriteLine("OK " + priv); return 0;
            }
            if (a.Length == 3 && a[0] == "sign")
            {
                using (var rsa = new RSACryptoServiceProvider()) using (var f = File.OpenRead(a[1]))
                {
                    rsa.PersistKeyInCsp = false; rsa.FromXmlString(File.ReadAllText(a[2]));
                    byte[] h; using (var sha = SHA256.Create()) h = sha.ComputeHash(f);
                    var sig = rsa.SignHash(h, CryptoConfig.MapNameToOID("SHA256"));
                    File.WriteAllText(a[1] + ".sig", Convert.ToBase64String(sig));
                }
                Console.WriteLine("OK " + a[1] + ".sig"); return 0;
            }
            if (a.Length == 3 && a[0] == "verify")
            {
                using (var rsa = new RSACryptoServiceProvider()) using (var f = File.OpenRead(a[1]))
                {
                    rsa.PersistKeyInCsp = false; rsa.FromXmlString(File.ReadAllText(a[2]));
                    byte[] h; using (var sha = SHA256.Create()) h = sha.ComputeHash(f);
                    bool ok = rsa.VerifyHash(h, CryptoConfig.MapNameToOID("SHA256"), Convert.FromBase64String(File.ReadAllText(a[1] + ".sig").Trim()));
                    Console.WriteLine(ok ? "VALID" : "INVALID"); return ok ? 0 : 1;
                }
            }
            Console.Error.WriteLine("HsbSign keygen <folder> | sign <file> <private.xml> | verify <file> <public.xml>"); return 64;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}

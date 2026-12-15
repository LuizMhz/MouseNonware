// mn-release: chaves e assinatura das versões do MouseNonware (Fase 7).
//
//   mn-release keygen <pasta>                         cria a chave privada (assinatura-privada.pem) e mostra a pública
//   mn-release sign <exe> <versão> <chave.pem> <sig>  assina o .exe e grava o .sig
//   mn-release verify <exe> <versão> <sig> <pública>  confere (a pública em Base64, a mesma do app)
//
// A chave PRIVADA nunca vai para o repositório nem para o GitHub: quem tiver ela consegue publicar
// uma versão que o app de todo mundo aceita.
using System.Security.Cryptography;
using MouseNonware.Storage.Updates;

if (args.Length == 0)
{
    return Usage();
}

try
{
    switch (args[0])
    {
        case "keygen" when args.Length == 2:
        {
            string folder = Path.GetFullPath(args[1]);
            string file = Path.Combine(folder, "assinatura-privada.pem");
            if (File.Exists(file))
            {
                Console.Error.WriteLine($"Já existe uma chave em {file}. Não sobrescrevo (trocar a chave quebra a atualização de quem já tem o app).");
                return 2;
            }

            Directory.CreateDirectory(folder);
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            File.WriteAllText(file, key.ExportPkcs8PrivateKeyPem());
            string pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
            File.WriteAllText(Path.Combine(folder, "assinatura-publica.txt"), pub);
            Console.WriteLine($"Chave privada: {file}");
            Console.WriteLine($"Chave pública (vai no app): {pub}");
            return 0;
        }

        case "sign" when args.Length == 5:
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(args[3]));
            SignatureDocument sig = ReleaseSignature.Sign(File.ReadAllBytes(args[1]), args[2], key);
            File.WriteAllText(args[4], ReleaseSignature.Serialize(sig));
            Console.WriteLine($"Assinado: versão {sig.Version}, SHA-256 {sig.Sha256}");
            return 0;
        }

        case "verify" when args.Length == 5:
        {
            SignatureDocument? sig = ReleaseSignature.Parse(File.ReadAllText(args[3]));
            bool ok = sig is not null && ReleaseSignature.Verify(File.ReadAllBytes(args[1]), args[2], sig, args[4].Trim());
            Console.WriteLine(ok ? "Assinatura confere." : "Assinatura NÃO confere.");
            return ok ? 0 : 1;
        }

        default:
            return Usage();
    }
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
{
    Console.Error.WriteLine(ex.Message);
    return 3;
}

static int Usage()
{
    Console.Error.WriteLine("Uso: mn-release keygen <pasta> | sign <exe> <versão> <chave.pem> <sig> | verify <exe> <versão> <sig> <pública>");
    return 64;
}

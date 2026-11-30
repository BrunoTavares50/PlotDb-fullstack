using System.Security.Cryptography;
using System.Text;

namespace Plot.WebAPI.Utils
{
    public class Criptografia
    {
        public static string GerarHash(string senha)
        {
            return BCrypt.Net.BCrypt.HashPassword(senha);
        }

        public static bool CompararHash(string senhaInformada, string senhaBanco)
        {
            if(string.IsNullOrEmpty(senhaInformada) || string.IsNullOrEmpty(senhaBanco))
                return false;

            if (!senhaBanco.StartsWith("$2", StringComparison.Ordinal))
            {
                var hashSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(senhaInformada)));
                return string.Equals(hashSha256, senhaBanco, StringComparison.OrdinalIgnoreCase);
            }

            try
            {
                return BCrypt.Net.BCrypt.Verify(senhaInformada, senhaBanco);
            }
            catch (BCrypt.Net.SaltParseException)
            {
                return false;
            }
        }
    }
}

using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ISecretProtector
{
    string Protect(string plainText);
    string Unprotect(string cipherText);

    /// <summary>True when the record uses a superseded scheme and should be re-encrypted with <see cref="Protect"/>.</summary>
    bool NeedsReprotect(string cipherText);
    string Mask(string plainText);
}

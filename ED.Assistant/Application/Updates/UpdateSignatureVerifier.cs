using System.Buffers;
using System.IO;
using System.Security.Cryptography;

namespace ED.Assistant.Application.Updates;

/// <summary>
/// Checks the <c>&lt;asset&gt;.sig</c> files CI writes with <c>installer/update-signing.sh</c>:
/// SHA-256, PKCS#1 v1.5 for RSA keys and DER-encoded ECDSA for EC keys (what <c>openssl dgst -sign</c> produces).
/// </summary>
internal sealed class UpdateSignatureVerifier
{
	public const string SignatureExtension = ".sig";

	// RSA-4096 is 512 bytes, ECDSA P-521 DER ~139: anything bigger isn't one of ours
	internal const int MaxSignatureSize = 4096;

	private const int MinRsaKeySize = 2048;

	private readonly ECDsa? _ecdsa;
	private readonly RSA? _rsa;

	private UpdateSignatureVerifier(ECDsa? ecdsa, RSA? rsa)
	{
		_ecdsa = ecdsa;
		_rsa = rsa;
	}

	/// <summary>
	/// Accepts base64 DER (SubjectPublicKeyInfo or PKCS#1 RSA) or PEM.
	/// Null when the key is missing, malformed or too weak: updates can't be verified then.
	/// </summary>
	public static UpdateSignatureVerifier? TryCreate(string? publicKey)
	{
		if (string.IsNullOrWhiteSpace(publicKey))
			return null;

		publicKey = publicKey.Trim();
		return publicKey.Contains("-----BEGIN", StringComparison.Ordinal)
			? FromPem(publicKey)
			: FromDer(publicKey);
	}

	/// <summary>The signature that belongs to <paramref name="asset"/> (same name + .sig), or null.</summary>
	public static UpdateAsset? FindSignature(UpdateRelease release, UpdateAsset asset)
	{
		var name = asset.Name + SignatureExtension;
		foreach (var candidate in release.Assets)
		{
			if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
				return candidate;
		}

		return null;
	}

	/// <summary>True if <paramref name="signature"/> signs the SHA-256 hash <paramref name="sha256"/>.</summary>
	public bool VerifyHash(ReadOnlySpan<byte> sha256, ReadOnlySpan<byte> signature)
	{
		if (sha256.Length != SHA256.HashSizeInBytes || signature.IsEmpty || signature.Length > MaxSignatureSize)
			return false;

		try
		{
			return _ecdsa is not null
				? _ecdsa.VerifyHash(sha256, signature, DSASignatureFormat.Rfc3279DerSequence)
				: _rsa!.VerifyHash(sha256, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
		}
		catch (CryptographicException)
		{
			return false; // malformed signature
		}
	}

	/// <summary>
	/// Copies <paramref name="source"/> to <paramref name="destination"/> and returns its SHA-256,
	/// so a download is hashed in the same pass instead of being read back from disk.
	/// </summary>
	public static async Task<byte[]> CopyAndHashAsync(Stream source, Stream destination,
		CancellationToken cancellationToken = default)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var buffer = ArrayPool<byte>.Shared.Rent(81920);
		try
		{
			int read;
			while ((read = await source.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
			{
				hash.AppendData(buffer, 0, read);
				await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}

		return hash.GetHashAndReset();
	}

	private static UpdateSignatureVerifier? FromPem(string pem)
	{
		// The PEM label tells RSA ("RSA PUBLIC KEY" / an RSA "PUBLIC KEY") from EC
		var ecdsa = ECDsa.Create();
		try
		{
			ecdsa.ImportFromPem(pem);
			return new UpdateSignatureVerifier(ecdsa, null);
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException)
		{
			ecdsa.Dispose();
		}

		var rsa = RSA.Create();
		try
		{
			rsa.ImportFromPem(pem);
			return FromRsa(rsa);
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException)
		{
			rsa.Dispose();
			return null;
		}
	}

	private static UpdateSignatureVerifier? FromDer(string base64)
	{
		byte[] der;
		try
		{
			der = Convert.FromBase64String(base64);
		}
		catch (FormatException)
		{
			return null;
		}

		var ecdsa = ECDsa.Create();
		try
		{
			ecdsa.ImportSubjectPublicKeyInfo(der, out var read);
			if (read == der.Length)
				return new UpdateSignatureVerifier(ecdsa, null);
		}
		catch (CryptographicException)
		{
		}

		ecdsa.Dispose();

		var rsa = RSA.Create();
		try
		{
			rsa.ImportSubjectPublicKeyInfo(der, out var read);
			if (read == der.Length)
				return FromRsa(rsa);
		}
		catch (CryptographicException)
		{
		}

		try
		{
			rsa.ImportRSAPublicKey(der, out var read);
			if (read == der.Length)
				return FromRsa(rsa);
		}
		catch (CryptographicException)
		{
		}

		rsa.Dispose();
		return null;
	}

	private static UpdateSignatureVerifier? FromRsa(RSA rsa)
	{
		if (rsa.KeySize >= MinRsaKeySize)
			return new UpdateSignatureVerifier(null, rsa);

		rsa.Dispose();
		return null;
	}
}

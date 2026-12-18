using System;
using System.IO;
using System.Security.Cryptography;

namespace WorldBuilder.Helpers
{
	public static class Helper
	{
		// Cryptographic RNG used to seed System.Random and to generate identifiers.
		private static readonly RNGCryptoServiceProvider CryptoRng = new RNGCryptoServiceProvider();
		private static readonly object CryptoLock = new object();

		// Returns a System.Random seeded from the OS cryptographic RNG.
		public static Random NewRandom()
		{
			byte[] seed = new byte[4];
			FillRandomBytes(seed);
			return new Random(BitConverter.ToInt32(seed, 0));
		}

		// Fills the buffer with cryptographically strong random bytes.
		public static void FillRandomBytes(byte[] buffer)
		{
			if (buffer == null) throw new ArgumentNullException("buffer");
			lock (CryptoLock)
				CryptoRng.GetBytes(buffer);
		}

		// Returns true when the value is a plain file name (no directory
		// separators, no invalid file name characters and not a relative path).
		public static bool IsSafeFileName(string name)
		{
			if (string.IsNullOrEmpty(name))
				return false;

			if (name == "." || name == "..")
				return false;

			if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0 || name.IndexOf(':') >= 0)
				return false;

			if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
				return false;

			return true;
		}

		/// <summary>
		///     Write an extended complement to 2
		/// </summary>
		public static void WriteComp2Ex(this BinaryWriter writer, uint bitCount)
		{
			uint dwordCount = bitCount >> 5;
			var highDwordBitCount = (int)(bitCount & 0x1F);
			writer.Write(dwordCount + 1);
			for (var i = 0; i < dwordCount; i++)
				writer.Write(0xffffffff);
			var highDword = (uint)(0xffffffffL >> (32 - highDwordBitCount)); //no, you can't just 0xffffffff >> (32 - highDwordBitCount);
			writer.Write(highDword);
		}

		/// <summary>
		///     Hash function - HashPJW. Returns a 32-bit uint value from a string.
		/// </summary>
		public static uint PjwHash(string ptr)
		{
			uint val = 0;
			foreach (char c in ptr)
			{
				val = (val << 4) + c;
				uint tmp = val & 0xf0000000;
				if (tmp == 0) continue;

				val = val ^ (tmp >> 24) ^ tmp;
			}
			return val;
		}
	}
}
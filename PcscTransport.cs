using System.Runtime.InteropServices;
using System.Text;

namespace TLV_Parser
{
	// A connected card the reader logic can talk to. The real one wraps a
	// PC/SC reader; tests script one.
	public interface ICardTransport : IDisposable
	{
		string Name { get; }
		string Atr { get; }
		byte[] Transmit(byte[] apdu);
	}

	// PC/SC via winscard.dll, without a NuGet dependency: list readers,
	// connect to one, exchange APDUs.
	public static class Pcsc
	{
		private const uint ScopeUser = 0;
		private const uint ShareShared = 2;
		private const uint ProtocolT0 = 1, ProtocolT1 = 2;
		private const uint LeaveCard = 0;
		private const uint NoReadersAvailable = 0x8010002E, NoService = 0x8010001D, ServiceStopped = 0x8010001E, ReaderUnavailable = 0x80100017, NoSmartcard = 0x8010000C, RemovedCard = 0x80100069, UnresponsiveCard = 0x80100066, UnpoweredCard = 0x80100067;

		[StructLayout(LayoutKind.Sequential)]
		private struct IoRequest { public uint Protocol; public uint PciLength; }

		[DllImport("winscard.dll")] private static extern uint SCardEstablishContext(uint scope, IntPtr r1, IntPtr r2, out IntPtr context);
		[DllImport("winscard.dll")] private static extern uint SCardReleaseContext(IntPtr context);
		[DllImport("winscard.dll", CharSet = CharSet.Unicode)] private static extern uint SCardListReadersW(IntPtr context, string? groups, byte[]? readers, ref uint length);
		[DllImport("winscard.dll", CharSet = CharSet.Unicode)] private static extern uint SCardConnectW(IntPtr context, string reader, uint shareMode, uint protocols, out IntPtr card, out uint activeProtocol);
		[DllImport("winscard.dll")] private static extern uint SCardDisconnect(IntPtr card, uint disposition);
		[DllImport("winscard.dll")] private static extern uint SCardTransmit(IntPtr card, ref IoRequest sendPci, byte[] send, uint sendLength, IntPtr recvPci, byte[] recv, ref uint recvLength);
		[DllImport("winscard.dll", CharSet = CharSet.Unicode)] private static extern uint SCardStatusW(IntPtr card, byte[]? readerName, ref uint nameLength, out uint state, out uint protocol, byte[] atr, ref uint atrLength);

		public static string Describe(uint code) => code switch
		{
			NoReadersAvailable => "No smart card reader is connected.",
			NoService or ServiceStopped => "The Windows Smart Card service is not running.",
			ReaderUnavailable => "The reader is not available.",
			NoSmartcard => "No card in the reader.",
			RemovedCard => "The card was removed.",
			UnresponsiveCard or UnpoweredCard => "The card did not respond; reseat it or try the other interface.",
			0x8010002F => "Communication with the card was lost: it left the field or moved during the commands. Hold it still on the reader.",
			0x80100068 => "The card was reset by another application or reader event.",
			_ => $"PC/SC error 0x{code:X8}"
		};

		public static IReadOnlyList<string> ListReaders()
		{
			uint rc = SCardEstablishContext(ScopeUser, IntPtr.Zero, IntPtr.Zero, out var ctx);
			if (rc == NoReadersAvailable) return Array.Empty<string>();
			if (rc != 0) throw new PcscException(rc);
			try
			{
				uint len = 0;
				rc = SCardListReadersW(ctx, null, null, ref len);
				if (rc == NoReadersAvailable) return Array.Empty<string>();
				if (rc != 0) throw new PcscException(rc);
				var buf = new byte[len * 2];
				rc = SCardListReadersW(ctx, null, buf, ref len);
				if (rc != 0) throw new PcscException(rc);
				return Encoding.Unicode.GetString(buf, 0, (int)len * 2)
					.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
			}
			finally { SCardReleaseContext(ctx); }
		}

		public static ICardTransport Connect(string reader)
		{
			uint rc = SCardEstablishContext(ScopeUser, IntPtr.Zero, IntPtr.Zero, out var ctx);
			if (rc != 0) throw new PcscException(rc);
			rc = SCardConnectW(ctx, reader, ShareShared, ProtocolT0 | ProtocolT1, out var card, out uint protocol);
			if (rc != 0) { SCardReleaseContext(ctx); throw new PcscException(rc); }
			return new Card(ctx, card, protocol, reader);
		}

		private sealed class Card : ICardTransport
		{
			private readonly IntPtr _ctx, _card;
			private readonly uint _protocol;
			public string Name { get; }
			public string Atr { get; }

			public Card(IntPtr ctx, IntPtr card, uint protocol, string name)
			{
				_ctx = ctx; _card = card; _protocol = protocol; Name = name;
				uint nameLen = 0, atrLen = 33;
				var atr = new byte[33];
				uint rc = SCardStatusW(card, null, ref nameLen, out _, out _, atr, ref atrLen);
				Atr = rc == 0 ? HexUtil.Hex(atr, 0, (int)atrLen) : "";
			}

			public byte[] Transmit(byte[] apdu)
			{
				var pci = new IoRequest { Protocol = _protocol, PciLength = 8 };
				var recv = new byte[258];
				uint recvLen = (uint)recv.Length;
				uint rc = SCardTransmit(_card, ref pci, apdu, (uint)apdu.Length, IntPtr.Zero, recv, ref recvLen);
				if (rc != 0) throw new PcscException(rc);
				return recv.Take((int)recvLen).ToArray();
			}

			public void Dispose()
			{
				SCardDisconnect(_card, LeaveCard);
				SCardReleaseContext(_ctx);
			}
		}
	}

	public sealed class PcscException : Exception
	{
		public uint Code { get; }
		public PcscException(uint code) : base(Pcsc.Describe(code)) { Code = code; }
	}
}

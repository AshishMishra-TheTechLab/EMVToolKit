using System.Text.RegularExpressions;

namespace TLV_Parser
{
	// Abbreviations used across the tool and its reports, in plain words.
	// The report appends the ones its text uses; the Glossary screen lists all.
	public static class Glossary
	{
		public static readonly IReadOnlyList<(string Term, string Meaning)> Terms = new List<(string, string)>
		{
			("AAC", "Application Authentication Cryptogram: the card declines the transaction."),
			("AC", "Application Cryptogram: the MAC the card computes over the transaction data (ARQC, TC or AAC)."),
			("AED", "United Arab Emirates dirham (ISO 4217 currency 784)."),
			("AFL", "Application File Locator (tag 94): which records the terminal reads and which are signed."),
			("AID", "Application Identifier (tags 4F / 84): RID plus the proprietary application extension."),
			("AIP", "Application Interchange Profile (tag 82): the functions the card supports (SDA, DDA, CDA, CVM, issuer authentication)."),
			("APDU", "Application Protocol Data Unit: a command sent to the card or its response."),
			("ARC", "Authorisation Response Code (tag 8A), for example 00 approved."),
			("ARPC", "Authorisation Response Cryptogram: the issuer's answer to the ARQC, proving the issuer approved."),
			("ARQC", "Authorisation Request Cryptogram: the card asks to go online to the issuer."),
			("ATC", "Application Transaction Counter (tag 9F36): increases with every GENERATE AC."),
			("ATR", "Answer To Reset: the card's first response when it is powered."),
			("ATS", "Answer To Select: the contactless equivalent of the ATR."),
			("AUC", "Application Usage Control (tag 9F07): where and for what the card may be used."),
			("BIN", "Bank Identification Number: the leading digits of the PAN that identify the issuer."),
			("CA", "Certification Authority: the payment scheme key that signs issuer certificates."),
			("CDA", "Combined DDA / Application Cryptogram: the card signs the GENERATE AC response."),
			("CDOL", "Card Risk Management Data Object List (tags 8C / 8D): the data the terminal sends with GENERATE AC."),
			("CID", "Cryptogram Information Data (tag 9F27): which cryptogram the card returned."),
			("CPA", "EMV Common Payment Application specification."),
			("CPACE", "EMV Common Payment Application Contactless Extension, used by domestic and closed-loop schemes."),
			("CSU", "Card Status Update: the issuer's instructions in an ARPC method 2."),
			("CTQ", "Card Transaction Qualifiers (tag 9F6C): contactless card preferences for CVM and online processing."),
			("CVC", "Card Verification Code: the 3-digit check value on the stripe (CVC1) or in the chip track data (iCVV / iCVC)."),
			("CVK", "Card Verification Key: the key the CVV / CVC is computed with."),
			("CVM", "Cardholder Verification Method: PIN, signature, or no CVM (tag 8E lists the card's rules)."),
			("CVN", "Cryptogram Version Number: which cryptogram algorithm the card uses (in the IAD)."),
			("CVR", "Card Verification Results: the card's own risk flags, inside the IAD."),
			("CVV", "Card Verification Value (Visa name for the CVC)."),
			("DDA", "Dynamic Data Authentication: the card signs terminal data with INTERNAL AUTHENTICATE."),
			("DDOL", "Dynamic Data Authentication Data Object List (tag 9F49)."),
			("DGI", "Data Grouping Identifier: the personalisation container a group of tags is written in (for example 0101 = SFI 1 record 1)."),
			("DOL", "Data Object List: a list of tags and lengths the card asks the terminal to supply."),
			("EMV", "Europay, Mastercard and Visa: the chip card specifications managed by EMVCo."),
			("fDDA", "fast DDA: the contactless (Visa qVSDC) form of DDA, signed inside the GPO response."),
			("FCI", "File Control Information: what the card returns to SELECT."),
			("GPO", "GET PROCESSING OPTIONS: starts the transaction; returns the AIP and AFL."),
			("IAC", "Issuer Action Codes (tags 9F0D, 9F0E, 9F0F): the issuer's default, denial and online rules."),
			("IAD", "Issuer Application Data (tag 9F10): CVN, CVR and counters sent to the issuer."),
			("ICC", "Integrated Circuit Card: the chip."),
			("iCVV", "Integrated-circuit CVV: the CVV in the chip's track 2 data, computed with service code 999, different from the stripe CVV."),
			("IMK", "Issuer Master Key: the issuer key the card's own keys are derived from (IMK-AC for cryptograms, IMK-SMI for script MACs, IMK-SMC for script encryption)."),
			("IPK", "Issuer Public Key: certified by the scheme CA in the issuer certificate (tag 90)."),
			("ISO", "International Organization for Standardization."),
			("KCV", "Key Check Value: the first bytes of a zero block encrypted under a key, to identify it without revealing it."),
			("KMC", "Key Management Center key: the card manufacturer key used to open a secure channel for personalisation."),
			("LRC", "Longitudinal Redundancy Check: the check character after the end sentinel of a stripe track."),
			("MAC", "Message Authentication Code."),
			("MK", "Master Key: the card's own key, derived from the IMK with the PAN and PSN."),
			("ODA", "Offline Data Authentication: SDA, DDA or CDA."),
			("PAN", "Primary Account Number: the card number (tag 5A)."),
			("PDOL", "Processing Options Data Object List (tag 9F38): the data the terminal sends with GPO."),
			("PIN", "Personal Identification Number."),
			("PPSE", "Proximity Payment System Environment (2PAY.SYS.DDF01): the contactless directory."),
			("PSE", "Payment System Environment (1PAY.SYS.DDF01): the contact directory."),
			("PSN", "PAN Sequence Number (tag 5F34)."),
			("PVT", "Personalisation Validation Tool: checks that personalised card data meets the rules."),
			("qVSDC", "quick Visa Smart Debit / Credit: Visa's contactless EMV mode."),
			("RID", "Registered Application Provider Identifier: the first 5 bytes of the AID, one per scheme."),
			("RFU", "Reserved for Future Use."),
			("SDA", "Static Data Authentication: the issuer's signature over the card's static data (tag 93)."),
			("SDAD", "Signed Dynamic Application Data (tag 9F4B)."),
			("SFI", "Short File Identifier: the file a record is read from."),
			("SK", "Session Key: derived from the MK and the ATC for one transaction."),
			("SMC", "Secure Messaging for Confidentiality: the key that encrypts script data (IMK-SMC)."),
			("SMI", "Secure Messaging for Integrity: the key that MACs issuer scripts (IMK-SMI)."),
			("SW", "Status Word: the two bytes ending every card response (9000 = success)."),
			("TAC", "Terminal Action Codes: the terminal's denial, online and default rules."),
			("TC", "Transaction Certificate: the card approves the transaction."),
			("TLV", "Tag-Length-Value: the encoding of EMV data."),
			("TRM", "Terminal Risk Management: floor limit, velocity and new-card checks."),
			("TTQ", "Terminal Transaction Qualifiers (tag 9F66): contactless reader capabilities."),
			("TVR", "Terminal Verification Results (tag 95): the terminal's findings, bit by bit."),
			("UN", "Unpredictable Number (tag 9F37): the terminal's random challenge."),
			("UPI", "UnionPay International."),
			("XEMV", "The tool's personalisation data format: DGIs in sequence after the XEMV prefix.")
		};

		// The terms a text uses, in glossary order.
		public static List<(string Term, string Meaning)> UsedIn(string text)
			=> Terms.Where(t => Regex.IsMatch(text, $@"(?<![A-Za-z]){Regex.Escape(t.Term)}(?![A-Za-z])")).ToList();
	}
}

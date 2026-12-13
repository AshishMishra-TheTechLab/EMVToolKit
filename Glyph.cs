namespace TLV_Parser
{
	// Segoe Fluent Icons / Segoe MDL2 Assets code points. Both fonts ship with
	// Windows and share these values, so no icon assets are needed and they
	// scale with DPI like text. Fallback characters are used when neither font
	// is present.
	public static class Glyph
	{
		public const string Parser      = "\uE8A5";  // document
		public const string Compare     = "\uE8AB";  // switch / two-way
		public const string Validate    = "\uE73E";  // check box
		public const string Ca          = "\uE192";  // certificate
		public const string Ipk         = "\uE72E";  // lock
		public const string Certify     = "\uE930";  // shield
		public const string Reader      = "\uE8C8";  // card
		public const string Schemes     = "\uE8EC";  // grid
		public const string IssuerKeys  = "\uE8D7";  // key
		public const string Issuer      = "\uE825";  // bank
		public const string CaKeys      = "\uE8F1";  // library
		public const string StatusWords = "\uE946";  // info
		public const string Glossary    = "\uE82D";  // book
		public const string Alu         = "\uE7B8";  // package
		public const string Profile     = "\uE9D5";  // checklist

		public const string Settings    = "\uE713";
		public const string Help        = "\uE897";
		public const string Search      = "\uE721";
		public const string Theme       = "\uE793";  // brightness
		public const string Menu        = "\uE700";  // hamburger
		public const string Open        = "\uE8E5";
		public const string Save        = "\uE74E";
		public const string Copy        = "\uE8C8";
		public const string Clear       = "\uE894";
		public const string Play        = "\uE768";
		public const string Refresh     = "\uE72C";
		public const string Report      = "\uE9D2";
		public const string Export      = "\uEDE1";
		public const string Add         = "\uE710";
		public const string Remove      = "\uE74D";
		public const string Check       = "\uE73E";
		public const string Create      = "\uE8FA";
		public const string Transaction = "\uE8A1";
		public const string ChevronUp   = "\uE70E";
		public const string ChevronDown = "\uE70D";
		public const string ChevronLeft = "\uE76B";
		public const string ChevronRight= "\uE76C";
		public const string Close       = "\uE711";
		public const string Pass        = "\uE73E";
		public const string Fail        = "\uE711";
		public const string Warn        = "\uE7BA";
		public const string Info        = "\uE946";
		public const string Idle        = "\uE9CE";  // circle ring
		public const string Empty       = "\uE7C3";  // page

		// Shown when the glyph font is missing: plain text still reads sensibly.
		public static string Safe(string g) => UiFonts.HasIconFont ? g : "";
	}
}

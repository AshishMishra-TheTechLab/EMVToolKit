using System;
using System.Collections.Generic;

namespace TLV_Parser
{
	// ── COMBINED ISO 3166-1 (COUNTRY) + ISO 4217 (CURRENCY) NUMERIC CODES ──
	// EMV stores both as n3 BCD (e.g. 5F28/9F1A country, 5F2A/9F42/9F51 currency).
	// The two standards share one numbering space, so one dictionary serves both:
	// Currency fields are empty when the numeric is not a valid ISO 4217 code,
	// Country fields are empty when the numeric is a currency-only code.
	public class IsoCode
	{
		public string Numeric { get; set; }
		public string Alpha3 { get; set; }
		public string Country { get; set; }
		public string Currency { get; set; }
		public string CurrencyName { get; set; }
	}

	public static class IsoCodesDictionary
	{
		public static IsoCode FindByNumeric(string numeric3)
		{
			return _byNumeric.TryGetValue(numeric3 ?? "", out var c) ? c : null;
		}

		public static IsoCode FindByAlpha3(string alpha3)
		{
			return _byAlpha3.TryGetValue(alpha3 ?? "", out var c) ? c : null;
		}

		private static readonly Dictionary<string, IsoCode> _byNumeric =
			new Dictionary<string, IsoCode>();
		private static readonly Dictionary<string, IsoCode> _byAlpha3 =
			new Dictionary<string, IsoCode>(StringComparer.OrdinalIgnoreCase);

		private static void Add(string numeric, string alpha3, string country,
			string currency, string currencyName)
		{
			var c = new IsoCode
			{
				Numeric = numeric,
				Alpha3 = alpha3,
				Country = country,
				Currency = currency,
				CurrencyName = currencyName
			};
			_byNumeric[numeric] = c;
			if (!string.IsNullOrEmpty(alpha3)) _byAlpha3[alpha3] = c;
		}

		static IsoCodesDictionary()
		{
			// ── COUNTRIES (ISO 3166-1 numeric). Currency columns filled when the
			//    same numeric is also that country's ISO 4217 currency number. ──
			Add("004", "AFG", "Afghanistan", "", "");
			Add("008", "ALB", "Albania", "ALL", "Albanian Lek");
			Add("010", "ATA", "Antarctica", "", "");
			Add("012", "DZA", "Algeria", "DZD", "Algerian Dinar");
			Add("016", "ASM", "American Samoa", "", "");
			Add("020", "AND", "Andorra", "", "");
			Add("024", "AGO", "Angola", "", "");
			Add("028", "ATG", "Antigua and Barbuda", "", "");
			Add("031", "AZE", "Azerbaijan", "", "");
			Add("032", "ARG", "Argentina", "ARS", "Argentine Peso");
			Add("036", "AUS", "Australia", "AUD", "Australian Dollar");
			Add("040", "AUT", "Austria", "", "");
			Add("044", "BHS", "Bahamas", "BSD", "Bahamian Dollar");
			Add("048", "BHR", "Bahrain", "BHD", "Bahraini Dinar");
			Add("050", "BGD", "Bangladesh", "BDT", "Bangladeshi Taka");
			Add("051", "ARM", "Armenia", "AMD", "Armenian Dram");
			Add("052", "BRB", "Barbados", "BBD", "Barbadian Dollar");
			Add("056", "BEL", "Belgium", "", "");
			Add("060", "BMU", "Bermuda", "BMD", "Bermudian Dollar");
			Add("064", "BTN", "Bhutan", "BTN", "Bhutanese Ngultrum");
			Add("068", "BOL", "Bolivia", "BOB", "Boliviano");
			Add("070", "BIH", "Bosnia and Herzegovina", "", "");
			Add("072", "BWA", "Botswana", "BWP", "Botswana Pula");
			Add("074", "BVT", "Bouvet Island", "", "");
			Add("076", "BRA", "Brazil", "", "");
			Add("084", "BLZ", "Belize", "BZD", "Belize Dollar");
			Add("086", "IOT", "British Indian Ocean Territory", "", "");
			Add("090", "SLB", "Solomon Islands", "SBD", "Solomon Islands Dollar");
			Add("092", "VGB", "British Virgin Islands", "", "");
			Add("096", "BRN", "Brunei Darussalam", "BND", "Brunei Dollar");
			Add("100", "BGR", "Bulgaria", "", "");
			Add("104", "MMR", "Myanmar", "MMK", "Myanmar Kyat");
			Add("108", "BDI", "Burundi", "BIF", "Burundian Franc");
			Add("112", "BLR", "Belarus", "", "");
			Add("116", "KHM", "Cambodia", "KHR", "Cambodian Riel");
			Add("120", "CMR", "Cameroon", "", "");
			Add("124", "CAN", "Canada", "CAD", "Canadian Dollar");
			Add("132", "CPV", "Cabo Verde", "CVE", "Cape Verdean Escudo");
			Add("136", "CYM", "Cayman Islands", "KYD", "Cayman Islands Dollar");
			Add("140", "CAF", "Central African Republic", "", "");
			Add("144", "LKA", "Sri Lanka", "LKR", "Sri Lankan Rupee");
			Add("148", "TCD", "Chad", "", "");
			Add("152", "CHL", "Chile", "CLP", "Chilean Peso");
			Add("156", "CHN", "China", "CNY", "Chinese Yuan Renminbi");
			Add("158", "TWN", "Taiwan", "", "");
			Add("162", "CXR", "Christmas Island", "", "");
			Add("166", "CCK", "Cocos (Keeling) Islands", "", "");
			Add("170", "COL", "Colombia", "COP", "Colombian Peso");
			Add("174", "COM", "Comoros", "KMF", "Comorian Franc");
			Add("175", "MYT", "Mayotte", "", "");
			Add("178", "COG", "Congo", "", "");
			Add("180", "COD", "Congo (Democratic Republic)", "", "");
			Add("184", "COK", "Cook Islands", "", "");
			Add("188", "CRI", "Costa Rica", "CRC", "Costa Rican Colon");
			Add("191", "HRV", "Croatia", "HRK", "Croatian Kuna (replaced by EUR)");
			Add("192", "CUB", "Cuba", "CUP", "Cuban Peso");
			Add("196", "CYP", "Cyprus", "", "");
			Add("203", "CZE", "Czechia", "CZK", "Czech Koruna");
			Add("204", "BEN", "Benin", "", "");
			Add("208", "DNK", "Denmark", "DKK", "Danish Krone");
			Add("212", "DMA", "Dominica", "", "");
			Add("214", "DOM", "Dominican Republic", "DOP", "Dominican Peso");
			Add("218", "ECU", "Ecuador", "", "");
			Add("222", "SLV", "El Salvador", "SVC", "El Salvador Colon");
			Add("226", "GNQ", "Equatorial Guinea", "", "");
			Add("230", "", "", "ETB", "Ethiopian Birr");
			Add("231", "ETH", "Ethiopia", "", "");
			Add("232", "ERI", "Eritrea", "ERN", "Eritrean Nakfa");
			Add("233", "EST", "Estonia", "", "");
			Add("234", "FRO", "Faroe Islands", "", "");
			Add("238", "FLK", "Falkland Islands", "FKP", "Falkland Islands Pound");
			Add("239", "SGS", "South Georgia and the South Sandwich Islands", "", "");
			Add("242", "FJI", "Fiji", "FJD", "Fijian Dollar");
			Add("246", "FIN", "Finland", "", "");
			Add("248", "ALA", "Aland Islands", "", "");
			Add("250", "FRA", "France", "", "");
			Add("254", "GUF", "French Guiana", "", "");
			Add("258", "PYF", "French Polynesia", "", "");
			Add("260", "ATF", "French Southern Territories", "", "");
			Add("262", "DJI", "Djibouti", "DJF", "Djiboutian Franc");
			Add("266", "GAB", "Gabon", "", "");
			Add("268", "GEO", "Georgia", "", "");
			Add("270", "GMB", "Gambia", "GMD", "Gambian Dalasi");
			Add("275", "PSE", "Palestine", "", "");
			Add("276", "DEU", "Germany", "", "");
			Add("288", "GHA", "Ghana", "", "");
			Add("292", "GIB", "Gibraltar", "GIP", "Gibraltar Pound");
			Add("296", "KIR", "Kiribati", "", "");
			Add("300", "GRC", "Greece", "", "");
			Add("304", "GRL", "Greenland", "", "");
			Add("308", "GRD", "Grenada", "", "");
			Add("312", "GLP", "Guadeloupe", "", "");
			Add("316", "GUM", "Guam", "", "");
			Add("320", "GTM", "Guatemala", "GTQ", "Guatemalan Quetzal");
			Add("324", "GIN", "Guinea", "GNF", "Guinean Franc");
			Add("328", "GUY", "Guyana", "GYD", "Guyanese Dollar");
			Add("332", "HTI", "Haiti", "HTG", "Haitian Gourde");
			Add("334", "HMD", "Heard Island and McDonald Islands", "", "");
			Add("336", "VAT", "Holy See (Vatican)", "", "");
			Add("340", "HND", "Honduras", "HNL", "Honduran Lempira");
			Add("344", "HKG", "Hong Kong", "HKD", "Hong Kong Dollar");
			Add("348", "HUN", "Hungary", "HUF", "Hungarian Forint");
			Add("352", "ISL", "Iceland", "ISK", "Icelandic Krona");
			Add("356", "IND", "India", "INR", "Indian Rupee");
			Add("360", "IDN", "Indonesia", "IDR", "Indonesian Rupiah");
			Add("364", "IRN", "Iran", "IRR", "Iranian Rial");
			Add("368", "IRQ", "Iraq", "IQD", "Iraqi Dinar");
			Add("372", "IRL", "Ireland", "", "");
			Add("376", "ISR", "Israel", "ILS", "Israeli New Shekel");
			Add("380", "ITA", "Italy", "", "");
			Add("384", "CIV", "Cote d'Ivoire", "", "");
			Add("388", "JAM", "Jamaica", "JMD", "Jamaican Dollar");
			Add("392", "JPN", "Japan", "JPY", "Japanese Yen");
			Add("398", "KAZ", "Kazakhstan", "KZT", "Kazakhstani Tenge");
			Add("400", "JOR", "Jordan", "JOD", "Jordanian Dinar");
			Add("404", "KEN", "Kenya", "KES", "Kenyan Shilling");
			Add("408", "PRK", "North Korea", "KPW", "North Korean Won");
			Add("410", "KOR", "South Korea", "KRW", "South Korean Won");
			Add("414", "KWT", "Kuwait", "KWD", "Kuwaiti Dinar");
			Add("417", "KGZ", "Kyrgyzstan", "KGS", "Kyrgyzstani Som");
			Add("418", "LAO", "Laos", "LAK", "Lao Kip");
			Add("422", "LBN", "Lebanon", "LBP", "Lebanese Pound");
			Add("426", "LSO", "Lesotho", "LSL", "Lesotho Loti");
			Add("428", "LVA", "Latvia", "", "");
			Add("430", "LBR", "Liberia", "LRD", "Liberian Dollar");
			Add("434", "LBY", "Libya", "LYD", "Libyan Dinar");
			Add("438", "LIE", "Liechtenstein", "", "");
			Add("440", "LTU", "Lithuania", "", "");
			Add("442", "LUX", "Luxembourg", "", "");
			Add("446", "MAC", "Macao", "MOP", "Macanese Pataca");
			Add("450", "MDG", "Madagascar", "", "");
			Add("454", "MWI", "Malawi", "MWK", "Malawian Kwacha");
			Add("458", "MYS", "Malaysia", "MYR", "Malaysian Ringgit");
			Add("462", "MDV", "Maldives", "MVR", "Maldivian Rufiyaa");
			Add("466", "MLI", "Mali", "", "");
			Add("470", "MLT", "Malta", "", "");
			Add("474", "MTQ", "Martinique", "", "");
			Add("478", "MRT", "Mauritania", "", "");
			Add("480", "MUS", "Mauritius", "MUR", "Mauritian Rupee");
			Add("484", "MEX", "Mexico", "MXN", "Mexican Peso");
			Add("492", "MCO", "Monaco", "", "");
			Add("496", "MNG", "Mongolia", "MNT", "Mongolian Tugrik");
			Add("498", "MDA", "Moldova", "MDL", "Moldovan Leu");
			Add("499", "MNE", "Montenegro", "", "");
			Add("500", "MSR", "Montserrat", "", "");
			Add("504", "MAR", "Morocco", "MAD", "Moroccan Dirham");
			Add("508", "MOZ", "Mozambique", "", "");
			Add("512", "OMN", "Oman", "OMR", "Omani Rial");
			Add("516", "NAM", "Namibia", "NAD", "Namibian Dollar");
			Add("520", "NRU", "Nauru", "", "");
			Add("524", "NPL", "Nepal", "NPR", "Nepalese Rupee");
			Add("528", "NLD", "Netherlands", "", "");
			Add("531", "CUW", "Curacao", "", "");
			Add("532", "ANT", "Netherlands Antilles", "ANG", "Netherlands Antillean Guilder");
			Add("533", "ABW", "Aruba", "AWG", "Aruban Florin");
			Add("534", "SXM", "Sint Maarten", "", "");
			Add("535", "BES", "Bonaire, Sint Eustatius and Saba", "", "");
			Add("540", "NCL", "New Caledonia", "", "");
			Add("548", "VUT", "Vanuatu", "VUV", "Vanuatu Vatu");
			Add("554", "NZL", "New Zealand", "NZD", "New Zealand Dollar");
			Add("558", "NIC", "Nicaragua", "NIO", "Nicaraguan Cordoba Oro");
			Add("562", "NER", "Niger", "", "");
			Add("566", "NGA", "Nigeria", "NGN", "Nigerian Naira");
			Add("570", "NIU", "Niue", "", "");
			Add("574", "NFK", "Norfolk Island", "", "");
			Add("578", "NOR", "Norway", "NOK", "Norwegian Krone");
			Add("580", "MNP", "Northern Mariana Islands", "", "");
			Add("581", "UMI", "United States Minor Outlying Islands", "", "");
			Add("583", "FSM", "Micronesia", "", "");
			Add("584", "MHL", "Marshall Islands", "", "");
			Add("585", "PLW", "Palau", "", "");
			Add("586", "PAK", "Pakistan", "PKR", "Pakistani Rupee");
			Add("590", "", "", "PAB", "Panamanian Balboa");
			Add("591", "PAN", "Panama", "", "");
			Add("598", "PNG", "Papua New Guinea", "PGK", "Papua New Guinean Kina");
			Add("600", "PRY", "Paraguay", "PYG", "Paraguayan Guarani");
			Add("604", "PER", "Peru", "PEN", "Peruvian Sol");
			Add("608", "PHL", "Philippines", "PHP", "Philippine Peso");
			Add("612", "PCN", "Pitcairn", "", "");
			Add("616", "POL", "Poland", "", "");
			Add("620", "PRT", "Portugal", "", "");
			Add("624", "GNB", "Guinea-Bissau", "", "");
			Add("626", "TLS", "Timor-Leste", "", "");
			Add("630", "PRI", "Puerto Rico", "", "");
			Add("634", "QAT", "Qatar", "QAR", "Qatari Riyal");
			Add("638", "REU", "Reunion", "", "");
			Add("642", "ROU", "Romania", "", "");
			Add("643", "RUS", "Russia", "RUB", "Russian Ruble");
			Add("646", "RWA", "Rwanda", "RWF", "Rwandan Franc");
			Add("652", "BLM", "Saint Barthelemy", "", "");
			Add("654", "SHN", "Saint Helena", "SHP", "Saint Helena Pound");
			Add("659", "KNA", "Saint Kitts and Nevis", "", "");
			Add("660", "AIA", "Anguilla", "", "");
			Add("662", "LCA", "Saint Lucia", "", "");
			Add("663", "MAF", "Saint Martin", "", "");
			Add("666", "SPM", "Saint Pierre and Miquelon", "", "");
			Add("670", "VCT", "Saint Vincent and the Grenadines", "", "");
			Add("674", "SMR", "San Marino", "", "");
			Add("678", "STP", "Sao Tome and Principe", "", "");
			Add("682", "SAU", "Saudi Arabia", "SAR", "Saudi Riyal");
			Add("686", "SEN", "Senegal", "", "");
			Add("688", "SRB", "Serbia", "", "");
			Add("690", "SYC", "Seychelles", "SCR", "Seychellois Rupee");
			Add("694", "SLE", "Sierra Leone", "SLL", "Sierra Leonean Leone (old)");
			Add("702", "SGP", "Singapore", "SGD", "Singapore Dollar");
			Add("703", "SVK", "Slovakia", "", "");
			Add("704", "VNM", "Vietnam", "VND", "Vietnamese Dong");
			Add("705", "SVN", "Slovenia", "", "");
			Add("706", "SOM", "Somalia", "SOS", "Somali Shilling");
			Add("710", "ZAF", "South Africa", "ZAR", "South African Rand");
			Add("716", "ZWE", "Zimbabwe", "", "");
			Add("724", "ESP", "Spain", "", "");
			Add("728", "SSD", "South Sudan", "SSP", "South Sudanese Pound");
			Add("729", "SDN", "Sudan", "", "");
			Add("732", "ESH", "Western Sahara", "", "");
			Add("740", "SUR", "Suriname", "", "");
			Add("744", "SJM", "Svalbard and Jan Mayen", "", "");
			Add("748", "SWZ", "Eswatini", "SZL", "Swazi Lilangeni");
			Add("752", "SWE", "Sweden", "SEK", "Swedish Krona");
			Add("756", "CHE", "Switzerland", "CHF", "Swiss Franc");
			Add("760", "SYR", "Syria", "SYP", "Syrian Pound");
			Add("762", "TJK", "Tajikistan", "", "");
			Add("764", "THA", "Thailand", "THB", "Thai Baht");
			Add("768", "TGO", "Togo", "", "");
			Add("772", "TKL", "Tokelau", "", "");
			Add("776", "TON", "Tonga", "TOP", "Tongan Pa'anga");
			Add("780", "TTO", "Trinidad and Tobago", "TTD", "Trinidad and Tobago Dollar");
			Add("784", "ARE", "United Arab Emirates", "AED", "UAE Dirham");
			Add("788", "TUN", "Tunisia", "TND", "Tunisian Dinar");
			Add("792", "TUR", "Turkiye", "", "");
			Add("795", "TKM", "Turkmenistan", "", "");
			Add("796", "TCA", "Turks and Caicos Islands", "", "");
			Add("798", "TUV", "Tuvalu", "", "");
			Add("800", "UGA", "Uganda", "UGX", "Ugandan Shilling");
			Add("804", "UKR", "Ukraine", "", "");
			Add("807", "MKD", "North Macedonia", "MKD", "Macedonian Denar");
			Add("818", "EGY", "Egypt", "EGP", "Egyptian Pound");
			Add("826", "GBR", "United Kingdom", "GBP", "Pound Sterling");
			Add("831", "GGY", "Guernsey", "", "");
			Add("832", "JEY", "Jersey", "", "");
			Add("833", "IMN", "Isle of Man", "", "");
			Add("834", "TZA", "Tanzania", "TZS", "Tanzanian Shilling");
			Add("840", "USA", "United States", "USD", "US Dollar");
			Add("850", "VIR", "US Virgin Islands", "", "");
			Add("854", "BFA", "Burkina Faso", "", "");
			Add("858", "URY", "Uruguay", "UYU", "Uruguayan Peso");
			Add("860", "UZB", "Uzbekistan", "UZS", "Uzbekistani Sum");
			Add("862", "VEN", "Venezuela", "", "");
			Add("876", "WLF", "Wallis and Futuna", "", "");
			Add("882", "WSM", "Samoa", "WST", "Samoan Tala");
			Add("887", "YEM", "Yemen", "YER", "Yemeni Rial");
			Add("894", "ZMB", "Zambia", "", "");

			// ── CURRENCY-ONLY NUMERICS (ISO 4217 codes with no matching
			//    ISO 3166 country number) ──
			Add("901", "", "", "TWD", "New Taiwan Dollar");
			Add("925", "", "", "SLE", "Sierra Leonean Leone");
			Add("926", "", "", "VED", "Venezuelan Bolivar Soberano (digital)");
			Add("927", "", "", "UYW", "Uruguayan Unidad Previsional");
			Add("928", "", "", "VES", "Venezuelan Bolivar Soberano");
			Add("929", "", "", "MRU", "Mauritanian Ouguiya");
			Add("930", "", "", "STN", "Sao Tome and Principe Dobra");
			Add("931", "", "", "CUC", "Cuban Convertible Peso");
			Add("932", "", "", "ZWL", "Zimbabwean Dollar");
			Add("933", "", "", "BYN", "Belarusian Ruble");
			Add("934", "", "", "TMT", "Turkmenistan Manat");
			Add("936", "", "", "GHS", "Ghanaian Cedi");
			Add("938", "", "", "SDG", "Sudanese Pound");
			Add("940", "", "", "UYI", "Uruguayan Peso en Unidades Indexadas");
			Add("941", "", "", "RSD", "Serbian Dinar");
			Add("943", "", "", "MZN", "Mozambican Metical");
			Add("944", "", "", "AZN", "Azerbaijani Manat");
			Add("946", "", "", "RON", "Romanian Leu");
			Add("947", "", "", "CHE", "WIR Euro");
			Add("948", "", "", "CHW", "WIR Franc");
			Add("949", "", "", "TRY", "Turkish Lira");
			Add("950", "", "", "XAF", "CFA Franc BEAC (Central Africa)");
			Add("951", "", "", "XCD", "East Caribbean Dollar");
			Add("952", "", "", "XOF", "CFA Franc BCEAO (West Africa)");
			Add("953", "", "", "XPF", "CFP Franc");
			Add("955", "", "", "XBA", "European Composite Unit (EURCO)");
			Add("956", "", "", "XBB", "European Monetary Unit (EMU-6)");
			Add("957", "", "", "XBC", "European Unit of Account 9 (EUA-9)");
			Add("958", "", "", "XBD", "European Unit of Account 17 (EUA-17)");
			Add("959", "", "", "XAU", "Gold");
			Add("960", "", "", "XDR", "IMF Special Drawing Rights (SDR)");
			Add("961", "", "", "XAG", "Silver");
			Add("962", "", "", "XPT", "Platinum");
			Add("964", "", "", "XPD", "Palladium");
			Add("965", "", "", "XUA", "ADB Unit of Account");
			Add("967", "", "", "ZMW", "Zambian Kwacha");
			Add("968", "", "", "SRD", "Surinamese Dollar");
			Add("969", "", "", "MGA", "Malagasy Ariary");
			Add("970", "", "", "COU", "Colombian Unidad de Valor Real");
			Add("971", "", "", "AFN", "Afghan Afghani");
			Add("972", "", "", "TJS", "Tajikistani Somoni");
			Add("973", "", "", "AOA", "Angolan Kwanza");
			Add("975", "", "", "BGN", "Bulgarian Lev");
			Add("976", "", "", "CDF", "Congolese Franc");
			Add("977", "", "", "BAM", "Bosnia and Herzegovina Convertible Mark");
			Add("978", "", "", "EUR", "Euro");
			Add("979", "", "", "MXV", "Mexican Unidad de Inversion (UDI)");
			Add("980", "", "", "UAH", "Ukrainian Hryvnia");
			Add("981", "", "", "GEL", "Georgian Lari");
			Add("984", "", "", "BOV", "Bolivian Mvdol");
			Add("985", "", "", "PLN", "Polish Zloty");
			Add("986", "", "", "BRL", "Brazilian Real");
			Add("990", "", "", "CLF", "Chilean Unidad de Fomento");
			Add("994", "", "", "XSU", "Sucre");
			Add("997", "", "", "USN", "US Dollar (Next day)");
			Add("999", "", "", "XXX", "No Currency");
		}
	}
}

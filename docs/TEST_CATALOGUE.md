# EMV TLV Parser — Test Catalogue

Every test case the application runs, as of 2026-10-26. Generated from the source (PvtChecks.cs, LiveTransaction.cs, OfflineTests.cs, CvvTests.cs, CertificationEngine.cs).

## Summary

| # | Area | Where it runs | Test cases |
|---|---|---|---|
| 1 | Validation checks | Card Reader: Read Card and Run Transaction | 134 |
| 2 | Transaction stages | Card Reader: Run Transaction (contact and contactless) | 22 |
| 3 | Offline cryptography tests | Card Reader: Run Transaction > selection box | 5 |
| 4 | CVV / PVV tests | Card Reader: Run Transaction > selection box | 5 |
| 5 | Certification checks | Certification screen (perso file) | 17 |
| | **Total** | | **183** |

## 1. Validation checks (134)

Run on every card read and transaction. Verdict per check: PASS / FAIL / N/A. Checks the plan does not cover are left out of the report.

| Group | Checks |
|---|---|
| PSE FCI | 11 |
| PSE records | 11 |
| Cryptography | 15 |
| CVM | 4 |
| Completion | 7 |
| GPO | 6 |
| Read application data | 6 |
| Rules | 28 |
| Application FCI | 12 |
| PSE vs application | 4 |
| Scheme | 9 |
| MagStripe | 15 |
| ICC vs magstripe | 6 |

### PSE FCI

| # | ID | Check |
|---|---|---|
| 1 | PSE FCI 010 | Directory FCI is a valid TLV structure and contains correct tags |
| 2 | PSE FCI 015 | All data elements in the directory FCI are present once |
| 3 | PSE FCI 020 | No other tags or padding in the root of the directory FCI besides tag 6F |
| 4 | PSE FCI 025 | Length of the FCI template is valid |
| 5 | PSE FCI 030 | The value of tag 84 is correct |
| 6 | PSE FCI 040 | No other tags or padding under tag 6F besides 84 and A5 |
| 7 | PSE FCI 050 | The value of tag 88 (SFI of the directory file) is correct |
| 8 | PSE FCI 060 | The value of tag 5F2D (language preference) is correct |
| 9 | PSE FCI 070 | The value of tag 9F11 (issuer code table index) is correct |
| 10 | PSE FCI 080 | At least one data element is present under tag BF0C |
| 11 | PSE FCI 085 | The data under tag BF0C contains no padding |

### PSE records

| # | ID | Check |
|---|---|---|
| 12 | PSE REC 010 | At least one directory record is present in the PSE |
| 13 | PSE REC 015 | Each directory record has a valid length |
| 14 | PSE REC 020 | Each directory record has a valid TLV structure (70 with 61 entries) |
| 15 | PSE REC 025 | No extra tags or padding in the directory records |
| 16 | PSE REC 026 | All data elements in each directory entry are present once |
| 17 | PSE REC 030 | Tag 9D (DDF name) is not present in the PSE |
| 18 | PSE REC 040 | At least one data element is present under tag 73 |
| 19 | PSE REC 050 | Length of tag 4F is correct (5..16) |
| 20 | PSE REC 060 | Tag 50 (application label) is ans, 1..16, special characters limited to space |
| 21 | PSE REC 070 | Tag 9F12 (preferred name) is ans, 1..16 |
| 22 | PSE REC 080 | Tag 87 (priority indicator) has length 1 and RFU bits zero |

### Cryptography

| # | ID | Check |
|---|---|---|
| 23 | SDA MandatoryDataElements 001 | Data elements mandatory for SDA are present |
| 24 | SDA MandatoryDataElements 002 | Tag 93 is not present when SDA is not supported |
| 25 | SDA Decipher SignedStaticData 001 | Signed static application data deciphers correctly |
| 26 | DDA MandatoryDataElements 001 | Data elements mandatory for DDA are present |
| 27 | DDA Decipher SignedDynamicData 001 | The DDA signature deciphers and is correctly formed |
| 28 | CDA MandatoryDataElements 001 | Data elements mandatory for CDA are present |
| 29 | CDA Decipher SignedDynamicData 001 | The CDA signature deciphers, the CID matches and the transaction data hash is right |
| 30 | Internal Authenticate Presence 001 | Only the signed dynamic application data is present in the INTERNAL AUTHENTICATE response |
| 31 | IssuerPublicKeyCertificate 001 | The issuer public key certificate deciphers and every field is correct |
| – | CA Key Expiry 001 | The CA public key has not expired (N/A when no CA expiry is recorded) |
| – | CA Key Expiry 002 | The issuer certificate expires no later than the CA public key (N/A when no CA expiry is recorded) |
| 32 | IssuerPublicKeyCertificate 002 | Issuer public key exponent and CA public key index are correct |
| 33 | ICCPublicKeyCertificate 001 | The ICC public key certificate deciphers and every field is correct |
| 34 | ICCPINEncPublicKeyCertificate 001 | The ICC PIN encipherment public key certificate deciphers correctly |
| 35 | ICCPINEncPublicKeyCertificate 002 | A PIN encipherment or ICC certificate is present when offline enciphered PIN is supported |

### CVM

| # | ID | Check |
|---|---|---|
| 36 | CVM 010 | Presence and format of the CVM list (8E) |
| 37 | CVM 020 | RFU items in the CVM list are unused |
| 38 | CVM 030 | The CVM list has no items that can never be used |
| 39 | CVM 040 | Consistency of the AIP and the CVM list |

### Completion

| # | ID | Check |
|---|---|---|
| 40 | GAC 010 | The GENERATE AC response has the correct format |
| 41 | GAC 015 | All data elements in the GENERATE AC response are present once |
| 42 | GAC 020 | CDOL1 (8C) is present and correctly formatted |
| 43 | GAC 030 | No unknown tags in CDOL1 |
| 44 | GAC 050 | CDOL2 (8D) is present and correctly formatted |
| 45 | GAC 060 | No unknown tags in CDOL2 |
| 46 | GAC 070 | TDOL (97) is correctly formatted |

### GPO

| # | ID | Check |
|---|---|---|
| 47 | GPO 001 | The GET PROCESSING OPTIONS response is correctly formatted |
| 48 | GPO 010 | Format and origin of the AIP |
| 49 | GPO 011 | All RFU bits of the AIP are zero |
| 50 | GPO 020 | Length and origin of the AFL |
| 51 | GPO 021 | Format and syntax of the AFL |
| 52 | GPO 030 | All data elements in the GPO response are present once |

### Read application data

| # | ID | Check |
|---|---|---|
| 53 | RAD 010 | Format and status word of the READ RECORD responses (SFI 1..10) |
| 54 | RAD 020 | Records do not contain tags retrieved with other commands |
| 55 | RAD 030 | READ RECORD responses contain no unknown tags |
| 56 | RAD 040 | All data elements in the records are present once |
| 57 | RAD 050 | GET DATA responses are TLV formatted with a valid length |
| 58 | RAD 060 | No retrieved data element has length 0 |

### Rules

| # | ID | Check |
|---|---|---|
| 59 | R 57 001 | Track 2 equivalent data (57) agrees with 5A, 5F24 and 5F30 and is well formed |
| 60 | R 5A 001 | The application PAN is present |
| 61 | R 5A 002 | The application PAN is correctly formatted |
| 62 | R 5F20 001 | Format and length of the cardholder name (5F20) |
| 63 | R 5F24 001 | The application expiration date is present |
| 64 | R 5F24 002 | The application expiration date is a valid YYMMDD |
| 65 | R 5F25 001 | The application effective date is a valid YYMMDD |
| 66 | R 5F25 002 | The effective date lies before the expiration date |
| 67 | R 5F28 001 | The issuer country code is correctly formatted |
| 68 | R 5F30 001 | Format and length of the service code (5F30) |
| 69 | R 5F34 001 | The PAN sequence number is correctly formatted |
| 70 | R 9F05 001 | Application discretionary data (9F05) length |
| 71 | R 9F07 001 | Application usage control (9F07) length |
| 72 | R 9F08 001 | Application version number (9F08) length |
| 73 | R 9F0B 001 | Cardholder name extended (9F0B) format and length |
| 74 | R 9F0D 001 | IAC-Default (9F0D) length |
| 75 | R 9F0E 001 | IAC-Denial (9F0E) length |
| 76 | R 9F0E 002 | The issuer action codes do not conflict (denial bits not also in online or default) |
| 77 | R 9F0F 001 | IAC-Online (9F0F) length |
| 78 | R 9F14 001 | Lower consecutive offline limit (9F14) length |
| 79 | R 9F1F 001 | Track 1 discretionary data (9F1F) length and format |
| 80 | R 9F23 001 | Upper consecutive offline limit (9F23) length |
| 81 | R 9F3B 001 | Application reference currency (9F3B) format and length |
| 82 | R 9F42 001 | Application currency code (9F42) length and format |
| 83 | R 9F43 001 | Application reference currency exponent (9F43) length |
| 84 | R 9F44 001 | Application currency exponent (9F44) length |
| 85 | R 9F4D 9F4F | Log entry (9F4D) and log format (9F4F) are both present or both absent |
| 86 | R 9F4F 001 | The log format (9F4F) is a correctly formatted DOL |

### Application FCI

| # | ID | Check |
|---|---|---|
| 87 | EXP FCI 010 | The explicitly selected application's FCI is a valid TLV structure |
| 88 | EXP FCI 015 | All data elements in the application FCI are present once |
| 89 | EXP FCI 020 | Tag 84 matches the AID that was selected |
| 90 | EXP FCI 030 | Tag 50 (application label) presence, format and length |
| 91 | EXP FCI 040 | Tag 87 format and length |
| 92 | EXP FCI 050 | Tag 9F11 value and length |
| 93 | EXP FCI 060 | Tag 9F38 (PDOL) is correctly formatted |
| 94 | EXP FCI 070 | Tag 5F2D has a correct value |
| 95 | EXP FCI 090 | At least one data element under tag BF0C |
| 96 | EXP FCI 095 | The data under BF0C contains no 00 or FF padding |
| 97 | EXP FCI 100 | Tag 9F12 format and length |
| 98 | EXP FCI 170 | Tag 9F4D (log entry) length |

### PSE vs application

| # | ID | Check |
|---|---|---|
| 99 | PSE EXP 010 | The explicitly selected application is present in the directory |
| 100 | PSE EXP 020 | Label, priority indicator, preferred name and issuer discretionary data are identical in the directory and the FCI |
| 101 | PSE EXP 030 | The issuer code table index is the same in the directory FCI and the application |
| 102 | PSE EXP 040 | The language preference is the same in the directory FCI and the application |

### Scheme

| # | ID | Check |
|---|---|---|
| 103 | SCH 001 | The application belongs to a defined scheme |
| 104 | SCH 010 | Data elements the scheme requires on the current interface are present |
| 105 | SCH 015 | Data elements the scheme recommends on the current interface are present |
| 106 | SCH 020 | The issuer application data (9F10) has the scheme layout |
| 107 | SCH 030 | Mastercard contactless: the AIP announces EMV mode (byte 2 bit 8) |
| 108 | SCH 040 | Visa contactless: the card completes in the GPO (qVSDC) |
| 109 | SCH 050 | The application carries a label (50) for the terminal to display |
| 109a | SCH 060 | The PPSE entry of the selected application announces the scheme's contactless kernel (9F2A); a domestic kernel ID is an observation |

### MagStripe

| # | ID | Check |
|---|---|---|
| 110 | MagStripe 010 | Track 2 is present and formatted as ISO 7813: PAN, = separator, YYMM, service code, discretionary data |
| 111 | MagStripe 020 | Track 1 is present and formatted as ISO 7813: format code B, PAN ^ name ^ YYMM, service code, discretionary data |
| 112 | MagStripe 030 | The PAN is the same on track 1 and track 2 |
| 113 | MagStripe 035 | The expiry date is the same on track 1 and track 2 |
| 114 | MagStripe 040 | The service code is the same on track 1 and track 2 |
| 115 | MagStripe 045 | The service code says a chip is present (first digit 2 or 6) |
| 116 | MagStripe 050 | The PAN on the stripe passes the Luhn check |
| 117 | MagStripe 110 | The cardholder name on track 1 is SURNAME/FIRST NAME in the allowed character set |
| 118 | MagStripe 120 | The expiry date on the stripe is not in the past |
| 119 | MagStripe 140 | Track 2 discretionary data is numeric and fits the track |
| 120 | MagStripe 145 | Track 1 discretionary data fits the track |
| 121 | MagStripe 150 | The CVV field at the given offset of track 2 is 3 digits |
| 122 | MagStripe 155 | The CVV field at the given offset of track 1 is 3 digits and equals the CVV on track 2 |
| 123 | MagStripe 200 | Track framing: the payload is read whether or not the sentinels (% ; ?) and LRC were typed |
| 124 | MagStripe 310 | Each service code digit is a value ISO 7813 defines |

### ICC vs magstripe

| # | ID | Check |
|---|---|---|
| 125 | R MagStripe 1 | The PAN on the stripe equals the application PAN (5A) on the chip |
| 126 | R MagStripe 2 | The expiry date on the stripe equals the application expiration date (5F24) |
| 127 | R MagStripe 3 | The service code on the stripe equals the chip's (track 2 equivalent data / 5F30) |
| 128 | R MagStripe 4 | The cardholder name on track 1 equals the chip's cardholder name (5F20) |
| 129 | R MagStripe 5 | The CVV on the stripe differs from the iCVV in the chip's track 2 equivalent data (same offset) |
| 130 | R MagStripe 6 | The CVV on track 1 differs from the chip's track 1 discretionary data (9F1F) at the same offset |

## 2. Transaction stages (22)

Each stage is one step of the transaction as a terminal and issuer host perform it; each has PASS / FAIL / WARN / INFO / NOT RUN and its commands in the report. Run on contact and on contactless.

| # | Stage | What it tests |
|---|---|---|
| 1 | Reset and ATR | Card answers to reset; ATR decoded (TS, T0, protocols, historical bytes). |
| 2 | Application selection | PSE / PPSE read and the application selected; FCI decoded. |
| 3 | Transaction log | Log entry (9F4D) and log records read when the FCI names a log. |
| 4 | GPO and records | GET PROCESSING OPTIONS with the PDOL; AIP and AFL; every AFL record read. |
| 5 | GET DATA | ATC, last online ATC, PIN try counter, log format and the scheme GET DATA objects. |
| 6 | Cardholder data | PAN (Luhn), expiry, track 2, cardholder name, consistency between them. |
| 7 | Processing restrictions | Mandatory data, application version, AUC, effective and expiry dates (TVR set). |
| 8 | Offline data authentication | CA key, issuer certificate (90), ICC certificate (9F46), static data hash. |
| 9 | Signed static application data | SDA: SSAD (93) verified with the issuer key. |
| 10 | Dynamic data authentication | DDA: INTERNAL AUTHENTICATE signature verified with the ICC key. |
| 11 | Dynamic data authentication (fDDA) | Contactless fDDA signature (9F4B) in the GPO response; formats 05 and 95 (UnionPay). |
| 12 | Combined DDA/AC (CDA) | CDA signature on GENERATE AC verified, transaction data hash code checked. |
| 13 | Cardholder verification | CVM list processed; offline PIN (plaintext / enciphered) verified; PIN try counter. |
| 14 | Terminal risk management | Floor limit, random selection, velocity checks (TVR set). |
| 15 | Terminal action analysis | TAC / IAC denial, online, default against the TVR; cryptogram type requested. |
| 16 | First GENERATE AC | ARQC / TC / AAC returned; CID, ATC, IAD decoded (Visa, M/Chip, CCD, UnionPay UICS). |
| 17 | First GENERATE AC (in GPO) | Contactless EMV mode: the cryptogram returned in the GPO response. |
| 18 | Cryptogram validation | ARQC recomputed from the IMK-AC: Visa CVN 10/18, EMV CSK, M/Chip, UnionPay PBOC session key. |
| 19 | Issuer authentication | ARPC method 1 or 2 sent (EXTERNAL AUTHENTICATE or tag 91). |
| 20 | Issuer script | PIN unblock / application unblock script with secure messaging (before or after final AC). |
| 21 | Second GENERATE AC | TC / AAC after issuer authentication; cryptogram validated. |
| 22 | Second GENERATE AC (unable to go online) | Second GENERATE AC when the host is not reached. |

## 3. Offline cryptography tests (5)

Ticked in the Run Transaction selection box. Each runs as its own transaction per interface, with its own verdict.

| # | ID | Test | What it tests |
|---|---|---|---|
| 1 | SDA | SDA | Signed static application data (93) recovers with the issuer key; the hash covers the records the AFL marks. |
| 2 | DDA | DDA | INTERNAL AUTHENTICATE (or contactless fDDA) signs the terminal data with the ICC key. |
| 3 | CDA | CDA | The first GENERATE AC is signed and the signature verifies with the ICC key. |
| 4 | CDA2 | CDA on 2nd GEN AC | The second GENERATE AC (after issuer authentication) is signed and verifies. Needs the IMK-AC. |
| 5 | IDN | IDN | Two signatures carry ICC dynamic numbers of 2 to 8 bytes that differ from each other. |

## 4. CVV / PVV tests (5)

Ticked in the Run Transaction selection box; they run after the transaction. The CVK, PVK and CVC offset come from the issuer key profile (editable in the box); the PIN for the PVV is typed and never saved or reported.

| # | ID | Test | What it tests |
|---|---|---|---|
| 1 | CVV-CHIP | Chip CVV / iCVC | The chip track 2 equivalent (57) carries the iCVV / iCVC computed with service code 999, not the stripe CVV. |
| 2 | CVV-MAG | Magstripe CVV / CVC1 | The typed stripe track 2 (and track 1) carries the CVV / CVC1 for its service code, not the iCVV; stripe PAN equals the chip PAN. |
| 3 | CVV2 | CVV2 / CVC2 | The 3-digit value printed on the card equals the CVV2 / CVC2 computed with the CVK and service code 000 (expiry YYMM or MMYY). |
| 4 | PVV-CHIP | Chip PVV | The PVKI + PVV in the chip track 2 equivalent (57) equal the Visa PVV computed with the PVK and the card's PIN. |
| 5 | PVV-MAG | Magstripe PVV | The PVKI + PVV on the typed stripe track 2 (and track 1) equal the Visa PVV computed with the PVK and the card's PIN. |

## 5. Certification checks (17)

Run on a personalisation file (XEMV / perso data) in the Certification screen.

| # | ID | Check | Reference |
|---|---|---|---|
| 1 | S-02 | PSE / PPSE directory structure | EMV Book 1 §12.2, Book B §3.3 |
| 2 | S-03 | FCI: DF name, PDOL, language and names | EMV Book 1 §11.3.4 |
| 3 | S-04 | AIP matches the authentication data present | EMV Book 3 Annex C1 |
| 4 | S-05 | AFL entries point to existing records | EMV Book 3 §10.2 |
| 5 | S-06 | Track 2 matches PAN, expiry and service code | EMV Book 3 §7.2, ISO 7813 |
| 6 | S-07 | Expiry and effective dates | EMV Book 3 §7.2 |
| 7 | S-08 | Country and currency codes | ISO 3166 / ISO 4217 |
| 8 | S-09 | CVM list well formed | EMV Book 3 §10.5 |
| 9 | S-10 | Issuer action codes and DOLs | EMV Book 3 §5.4, §10.7 |
| 10 | S-11 | Certificate chain: CA → issuer (90) → ICC (9F46) → SSAD (93) | EMV Book 2 §5, §6 |
| 11 | S-12 | Key data present and well formed | Scheme key management spec |
| 12 | K-01 | ICC master keys derived from the IMK match DGI 8000 / 8001 | EMV Book 2 A1.4 |
| 13 | K-02 | Reference ARQC from the card keys verifies with the issuer keys | EMV Book 2 §8.1, A1.2, A1.3 |
| 14 | K-03 | Secure messaging keys (SMI / SMC) and a reference script MAC | EMV Book 2 §9, A1.3.2 |
| 15 | K-04 | Track 2 iCVV against the CVK | Visa CVV generation; ISO 7813 |
| 16 | S-13 | Offline limits: lower not above upper | Scheme application spec |
| 17 | S-14 | Contact and contactless data agree | Scheme perso spec |

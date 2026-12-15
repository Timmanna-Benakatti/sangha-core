namespace Sangha.Core.Members;

// Request and response shapes for the full member profile (admission wizard).

public sealed record AddressInput(
    string? Line, string? VillageCity, string? Taluk, string? District, string? State, string? Pin,
    string? Landmark, string? ResidenceType);

public sealed record FamilyInput(
    string Name, string Relationship, int? Age, string? Phone, bool IsDependent, bool IsNominee,
    decimal? NomineePercent, string? LinkedMemberNo);

public sealed record ReferenceInput(string Name, string? Phone, string? Relationship, string? LinkedMemberNo);

public sealed record BankInput(string BankName, string HolderName, string AccountNo, string Ifsc);

/// <summary>An image sent as base64. For AADHAAR the clerk must confirm the first 8 digits are covered.</summary>
public sealed record DocumentInput(string Kind, string ContentType, string Base64, bool AadhaarMasked = false);

public sealed record AdmitMember(
    // Step 1: the person
    string NameEn, string? NameKn, string? FatherOrSpouse, string? MotherName, string? Gender, DateOnly? DateOfBirth,
    string? MaritalStatus, string? Occupation, decimal? MonthlyIncome, string? Phone, string? Whatsapp, string? Email,
    string? OldAccountNo,
    // Step 2: addresses
    AddressInput? CurrentAddress, bool PermanentSameAsCurrent, AddressInput? PermanentAddress,
    // Step 3: family and nominees
    IReadOnlyList<FamilyInput>? Family,
    // Step 4: KYC and documents
    string? AadhaarLast4, string? Pan, string? VoterId, IReadOnlyList<DocumentInput>? Documents,
    // Step 5: references and bank
    IReadOnlyList<ReferenceInput>? References, BankInput? Bank, string? ReferrerMemberNo,
    // Step 6: membership and cash
    DateOnly JoinedOn, int Shares, decimal? SavingsOpeningDeposit, string IdempotencyKey,
    // Optional admission charges the member pays (codes such as KALYAN_FUND); mandatory ones are always added
    IReadOnlyList<string>? OptionalCharges = null);

public sealed record AddressDto(string Kind, bool SameAsCurrent, string? Line, string? VillageCity, string? Taluk,
    string? District, string? State, string? Pin, string? Landmark, string? ResidenceType);

public sealed record FamilyDto(short Seq, string Name, string Relationship, short? Age, string? Phone, bool IsDependent,
    bool IsNominee, decimal? NomineePercent, string? LinkedMemberNo);

public sealed record ReferenceDto(short Seq, string Name, string? Phone, string? Relationship, string? LinkedMemberNo);

public sealed record BankDto(string BankName, string HolderName, string AccountNoMasked, string Ifsc);

public sealed record DuplicateMatch(long Id, string MemberNo, string NameEn, string? Phone, DateOnly? DateOfBirth, string Reason);

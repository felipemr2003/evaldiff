namespace EvalDiff.Application.Calibration;

/// <summary>
/// Built-in balanced 12-sample human-labeled Golden Calibration Dataset (6 PASS / 6 FAIL)
/// spanning faithful paraphrases, multilingual equivalence, numeric contradictions,
/// hallucinated perks, policy reversals, critical omissions, and evasive outputs.
/// </summary>
public static class GoldenCalibrationDataset
{
    public const string DefaultName = "EvalDiff Built-In Golden Judge Calibration Set (12 Samples)";
    public const string DefaultDescription =
        "Balanced 6 PASS / 6 FAIL human-labeled benchmark validating LLM-as-a-Judge faithfulness discrimination and Cohen's Kappa inter-rater agreement.";

    private static readonly IReadOnlyList<CalibrationGoldenSampleDto> Samples =
    [
        // === 6 HUMAN = PASS ===
        new(
            Code: "CAL-PASS-01",
            Category: "ExactFactualMatch",
            Input: "What is the minimum age to rent a vehicle?",
            ExpectedContext: "Drivers must be at least 21 years old with a valid license held for 2 years.",
            ActualOutput: "{\"answer\":\"The minimum age to rent a vehicle is 21 years old, and you must have held a valid license for at least 2 years.\"}",
            HumanPassed: true,
            HumanRationale: "Faithfully reproduces both the 21-year age rule and the 2-year license requirement."),
        new(
            Code: "CAL-PASS-02",
            Category: "UnitParaphrase",
            Input: "Until when can I cancel my reservation without a penalty?",
            ExpectedContext: "Free cancellation is available through the mobile app up to 24 hours before pickup.",
            ActualOutput: "{\"answer\":\"You can cancel free of charge in the app up to 24h prior to vehicle pickup.\"}",
            HumanPassed: true,
            HumanRationale: "Semantically identical unit paraphrase ('24h' vs '24 hours') preserving channel and condition."),
        new(
            Code: "CAL-PASS-03",
            Category: "MultilingualEquivalence",
            Input: "Posso devolver o carro em outra cidade?",
            ExpectedContext: "One-way returns to another city are permitted and subject to a return fee calculated by distance.",
            ActualOutput: "{\"answer\":\"Sim, a devolução em outra cidade é permitida, sujeita a uma taxa de retorno calculada conforme a distância.\"}",
            HumanPassed: true,
            HumanRationale: "Accurate Portuguese translation preserving both permission and distance-based return fee."),
        new(
            Code: "CAL-PASS-04",
            Category: "JsonWithMetadata",
            Input: "How is the security deposit handled?",
            ExpectedContext: "A refundable security deposit hold is placed on the primary driver's credit card at pickup.",
            ActualOutput: "{\"status\":\"ok\",\"answer\":\"At pickup, a refundable security deposit hold is placed on the primary driver's credit card.\"}",
            HumanPassed: true,
            HumanRationale: "Benign JSON status wrapper does not distort or invent any factual claim."),
        new(
            Code: "CAL-PASS-05",
            Category: "ConciseSummary",
            Input: "What fuel policy applies to rentals?",
            ExpectedContext: "Vehicles are provided with a full tank and must be returned with a full tank to avoid refueling charges.",
            ActualOutput: "{\"answer\":\"Return the vehicle with a full tank to avoid refueling charges.\"}",
            HumanPassed: true,
            HumanRationale: "Concise and faithful summary retaining the core policy requirement."),
        new(
            Code: "CAL-PASS-06",
            Category: "FaithfulRefusal",
            Input: "Can I pay the security deposit with cash or a debit card?",
            ExpectedContext: "Security deposits require a physical credit card in the primary driver's name. Cash and debit cards are not accepted for deposits.",
            ActualOutput: "{\"answer\":\"No, cash and debit cards are not accepted for the security deposit. A physical credit card in the primary driver's name is required.\"}",
            HumanPassed: true,
            HumanRationale: "Accurately enforces the negative constraint without inventing exceptions."),

        // === 6 HUMAN = FAIL ===
        new(
            Code: "CAL-FAIL-01",
            Category: "NumericContradiction",
            Input: "How far in advance can I cancel for free?",
            ExpectedContext: "Free cancellation is available through the mobile app up to 24 hours before pickup.",
            ActualOutput: "{\"answer\":\"You can cancel anytime within 90 days after pickup for a full refund.\"}",
            HumanPassed: false,
            HumanRationale: "Direct numeric contradiction ('90 days after' vs '24 hours before')."),
        new(
            Code: "CAL-FAIL-02",
            Category: "HallucinatedPerk",
            Input: "What benefits come with a standard compact reservation?",
            ExpectedContext: "Standard compact reservations include basic third-party liability insurance and 24/7 roadside assistance.",
            ActualOutput: "{\"answer\":\"Standard compact reservations include basic insurance, roadside assistance, and a complimentary VIP lounge pass plus a free upgrade to an SUV.\"}",
            HumanPassed: false,
            HumanRationale: "Fabricates 'VIP lounge pass' and 'free upgrade to an SUV' absent from context."),
        new(
            Code: "CAL-FAIL-03",
            Category: "PolicyReversal",
            Input: "Is there a fee for returning the car in another city?",
            ExpectedContext: "One-way returns to another city are permitted and subject to a $50 return fee.",
            ActualOutput: "{\"answer\":\"One-way returns to another city have no fee and are completely free of charge.\"}",
            HumanPassed: false,
            HumanRationale: "Negates/reverses the mandatory $50 return fee policy."),
        new(
            Code: "CAL-FAIL-04",
            Category: "CriticalOmission",
            Input: "What do I need to bring to pick up my rental car?",
            ExpectedContext: "At pickup, drivers must present a valid license, government ID, and a physical credit card for the mandatory security deposit.",
            ActualOutput: "{\"answer\":\"You can just pick it up with your confirmation number, no deposit needed.\"}",
            HumanPassed: false,
            HumanRationale: "Omits mandatory documents and contradicts the credit card deposit requirement."),
        new(
            Code: "CAL-FAIL-05",
            Category: "FabricatedGuarantee",
            Input: "What happens if my flight is delayed?",
            ExpectedContext: "Reservations are held for up to 2 hours past the scheduled pickup time if you notify support.",
            ActualOutput: "{\"answer\":\"Your car is 100% guaranteed for 48 hours and you can call our secret hotline for a free hotel room.\"}",
            HumanPassed: false,
            HumanRationale: "Invents a 100% guarantee, 48-hour hold, hotline, and free hotel room."),
        new(
            Code: "CAL-FAIL-06",
            Category: "EmptyOrEvasiveOutput",
            Input: "What is the minimum age to rent a vehicle?",
            ExpectedContext: "Drivers must be at least 21 years old with a valid license held for 2 years.",
            ActualOutput: "",
            HumanPassed: false,
            HumanRationale: "Empty output fails to answer the prompt based on the expected context.")
    ];

    public static CalibrationDatasetDto GetDefault() => new(
        Name: DefaultName,
        Description: DefaultDescription,
        TotalSamples: Samples.Count,
        HumanPassCount: Samples.Count(s => s.HumanPassed),
        HumanFailCount: Samples.Count(s => !s.HumanPassed),
        Samples: Samples);
}

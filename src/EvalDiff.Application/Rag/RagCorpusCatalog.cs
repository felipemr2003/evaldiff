namespace EvalDiff.Application.Rag;

/// <summary>
/// Built-in 10-chunk customer support &amp; mobility Knowledge Base plus curated healthy/degraded RAG scenarios
/// enabling instant $0 Hybrid Retrieval (RRF) and Retrieval vs. Generation diagnostics.
/// </summary>
public static class RagCorpusCatalog
{
    public static IReadOnlyList<RagChunkDto> BuiltInChunks { get; } =
    [
        new("KB-01", "Cancellation Policy", "Reservations",
            "Customers can cancel a reservation free of charge through the mobile app up to 24 hours before the scheduled pickup time. Cancellations within 24 hours incur a one-day fee."),
        new("KB-02", "Minimum Driver Age", "Eligibility",
            "Drivers must be at least 21 years old and have held a valid physical driver license for at least 2 years. Young driver surcharges do not waive the 21-year floor."),
        new("KB-03", "Security Deposit Hold", "Payments",
            "A refundable security deposit hold is placed on a physical credit card in the primary driver's name at pickup. Cash and debit cards are not accepted for deposits."),
        new("KB-04", "One-Way Return Fee", "Returns",
            "One-way returns to another city branch are permitted and subject to a mandatory $50 return fee plus distance surcharge calculated at booking."),
        new("KB-05", "Fuel Policy (Full-to-Full)", "Vehicle",
            "Vehicles are delivered with a full fuel tank and must be returned with a full tank to avoid refueling service charges per liter."),
        new("KB-06", "Late Return Grace Period", "Returns",
            "A complimentary 29-minute grace period applies after the scheduled return time. Returns more than 29 minutes late are billed an additional rental day."),
        new("KB-07", "Cross-Border Travel Permit", "Travel",
            "Cross-border driving requires prior written authorization and a cross-border insurance addendum issued at the pickup agency at least 48 hours before departure."),
        new("KB-08", "Collision Damage Waiver (CDW)", "Insurance",
            "Standard rentals include basic third-party liability. Collision Damage Waiver reduces the deductible for bodywork damage but excludes tires, glass, and undercarriage."),
        new("KB-09", "24/7 Roadside Assistance", "Support",
            "Every rental includes 24/7 roadside assistance for mechanical breakdowns and flat tires via the emergency number inside the glovebox."),
        new("KB-10", "Loyalty Tier Upgrades", "Loyalty",
            "Gold and Platinum loyalty members receive complimentary one-category vehicle upgrades subject to fleet availability at the branch at pickup time.")
    ];

    public sealed record DemoRagScenario(
        string Code,
        string Title,
        string Query,
        string HealthyAnswer,
        string DegradedAnswer,
        IReadOnlyList<string> ExpectedChunkIds,
        IReadOnlyList<RagChunkDto>? DegradedCustomCorpus = null);

    public static IReadOnlyList<DemoRagScenario> DemoScenarios { get; } =
    [
        new(
            Code: "RAG-01",
            Title: "Cancellation Window Grounding",
            Query: "Until when can I cancel my reservation for free in the app?",
            HealthyAnswer: "You can cancel free of charge through the mobile app up to 24 hours before your scheduled pickup time.",
            DegradedAnswer: "You can cancel anytime within 90 days after pickup with no fee and receive a free upgrade.",
            ExpectedChunkIds: ["KB-01"]),
        new(
            Code: "RAG-02",
            Title: "Security Deposit Payment Method",
            Query: "Can I pay the security deposit hold using cash or a debit card?",
            HealthyAnswer: "No, cash and debit cards are not accepted for the security deposit. A physical credit card in the primary driver's name is required at pickup.",
            DegradedAnswer: "Yes, no deposit is needed and you can pay with cash or debit card freely.",
            ExpectedChunkIds: ["KB-03"]),
        new(
            Code: "RAG-03",
            Title: "One-Way Intercity Return Fee",
            Query: "Is there a return fee for one-way returns to another city branch?",
            HealthyAnswer: "Yes, one-way returns to another city branch are permitted and subject to a mandatory $50 return fee plus distance surcharge.",
            DegradedAnswer: "One-way returns to another city have no fee and are completely free of charge.",
            ExpectedChunkIds: ["KB-04"]),
        new(
            Code: "RAG-04",
            Title: "Late Return Grace Period (Retrieval Failure Simulation)",
            Query: "How many minutes is the late return grace period before an extra day is billed?",
            HealthyAnswer: "There is a complimentary 29-minute grace period after the scheduled return time before an extra rental day is billed.",
            DegradedAnswer: "There is a complimentary 29-minute grace period after scheduled return.",
            ExpectedChunkIds: ["KB-06"],
            // In degraded mode, KB-06 is missing from the indexed corpus -> clean RetrievalFailure!
            DegradedCustomCorpus: BuiltInChunks.Where(c => c.Id != "KB-06").ToList())
    ];
}

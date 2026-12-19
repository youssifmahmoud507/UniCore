namespace UniCore.IntegrationTests.Infrastructure
{
    // The certificate fee is looked up by code across ALL universities and must exist exactly once (FEE_CODE_AMBIGUOUS otherwise).
    // Every test that needs it creates it through here, in one fixed university, so the order of the tests does not matter.
    internal static class ServiceFees
    {
        public static readonly Guid UniversityId = new("c0de0000-0000-4000-8000-0000000ce471");

        public static async Task EnsureCertificateFeeAsync(ApiClient client, string admin)
        {
            var fee = await client.PostAsync("/api/v1/fee-definitions", new { universityId = UniversityId, code = "CERTIFICATE", name = "Certificate fee", description = "x", defaultAmount = 50m }, admin);

            Assert.True(fee.Code is 201 or 409, "certificate fee definition: " + fee.Code);
        }
    }
}

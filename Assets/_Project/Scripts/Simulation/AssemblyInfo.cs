// EditMode tests set robot condition and other internal state directly.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("KardashevAscent.Simulation.Tests")]
// the NEXT STEP rule-order tests feed the simulation's own statistics (robot time driving to charge) directly
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("KardashevAscent.AdvisorTests")]

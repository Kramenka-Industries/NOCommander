namespace NuclearOptionCommander;

internal sealed class CommanderPersistentOperations
{
    private readonly CommanderMobileEmplacementService mobileEmplacementService;

    internal CommanderPersistentOperations(CommanderMobileEmplacementService mobileEmplacementService)
    {
        this.mobileEmplacementService = mobileEmplacementService;
    }

    internal void Tick()
    {
        mobileEmplacementService.TickPersistent();
    }
}

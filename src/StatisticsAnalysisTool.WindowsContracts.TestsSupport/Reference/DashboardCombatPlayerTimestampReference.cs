// Frozen upstream v10.0.3 PlayerGameObject constructor/timestamp properties. Neutral UTC host only.
using DateTime = StatisticsAnalysisTool.WindowsContracts.TestsSupport.CombatReferenceDateTime;
namespace StatisticsAnalysisTool.Models.NetworkModel;
public sealed partial class PlayerGameObject
{
    public PlayerGameObject(long? objectId)
    {
        ObjectId ??= objectId;
        LastUpdate = DateTime.UtcNow.Ticks;
    }

    public Guid UserGuid
    {
        get;
        init
        {
            field = value;
            LastUpdate = DateTime.UtcNow.Ticks;
        }
    }

    public Guid? InteractGuid
    {
        get;
        set
        {
            field = value;
            LastUpdate = DateTime.UtcNow.Ticks;
        }
    }

    public CharacterEquipment CharacterEquipment
    {
        get;
        set
        {
            field = value;
            LastUpdate = DateTime.UtcNow.Ticks;
        }
    }

    public List<ActionInterval> CombatTimes
    {
        get;
        set
        {
            field = value;
            LastUpdate = DateTime.UtcNow.Ticks;
        }
    } = [];
}

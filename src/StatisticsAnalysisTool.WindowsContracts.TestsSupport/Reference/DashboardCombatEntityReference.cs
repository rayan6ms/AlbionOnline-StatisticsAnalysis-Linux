// Frozen upstream v10.0.3 EntityController method bodies; only platform/model hosts are neutral.
using System.Collections.Concurrent;
using DateTime = StatisticsAnalysisTool.WindowsContracts.TestsSupport.CombatReferenceDateTime;
using Serilog;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models.NetworkModel;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed partial class DashboardCombatEntityReference
{
    public void AddEntity(Entity entity)
    {
        PlayerGameObject gameObject;

        if (_knownEntities.TryRemove(entity.UserGuid, out var oldEntity))
        {
            RemoveObjectIdIndex(oldEntity);
            // Parties are recreated several times in HCE's and therefore the ObjectId may only be set to zero once after a map change.
            // However, this must not happen in AddEntity
            long? newUserObjectId = oldEntity.ObjectId;
            if (entity.ObjectId != null)
            {
                newUserObjectId = entity.ObjectId;
            }

            gameObject = new PlayerGameObject(newUserObjectId)
            {
                Name = entity.Name,
                ObjectType = entity.ObjectType,
                UserGuid = entity.UserGuid,
                Guild = string.Empty == entity.Guild ? oldEntity.Guild : entity.Guild,
                Alliance = string.Empty == entity.Alliance ? oldEntity.Alliance : entity.Alliance,
                InteractGuid = entity.InteractGuid == Guid.Empty || entity.InteractGuid == null ? oldEntity.InteractGuid : entity.InteractGuid,
                ObjectSubType = entity.ObjectSubType,
                CharacterEquipment = entity.CharacterEquipment ?? oldEntity.CharacterEquipment,
                CombatStart = oldEntity.CombatStart,
                CombatTime = oldEntity.CombatTime,
                Damage = oldEntity.Damage,
                Heal = oldEntity.Heal,
                TakenDamage = oldEntity.TakenDamage,
                CombatTimes = oldEntity.CombatTimes,
                Overhealed = oldEntity.Overhealed,
                LastContributionWeaponItemIndex = oldEntity.LastContributionWeaponItemIndex,
                IsInParty = oldEntity.IsInParty,
                Spells = oldEntity.Spells
            };

            gameObject.CopyDamageMeterContentStatsFrom(oldEntity);
        }
        else
        {
            gameObject = new PlayerGameObject(entity.ObjectId)
            {
                Name = entity.Name,
                ObjectType = entity.ObjectType,
                UserGuid = entity.UserGuid,
                Guild = entity.Guild,
                Alliance = entity.Alliance,
                ObjectSubType = entity.ObjectSubType,
                CharacterEquipment = entity.CharacterEquipment
            };

            if (gameObject.ObjectSubType == GameObjectSubType.LocalPlayer)
            {
                RemoveStaleLocalEntities(gameObject.UserGuid);
            }
        }

        // When players in a group and go to the Mist, the party player is indicated as PA
        if (gameObject.Name == "PA" && oldEntity?.Name != null)
        {
            gameObject.Name = oldEntity.Name;
        }

        if (entity.ObjectId is not null && _tempCharacterEquipmentData.TryGetValue((long) entity.ObjectId, out var characterEquipmentData))
        {
            ResetTempCharacterEquipment();
            gameObject.CharacterEquipment = characterEquipmentData.CharacterEquipment;
            _tempCharacterEquipmentData.TryRemove((long) entity.ObjectId, out _);
        }

        RememberCharacterEquipment(gameObject.UserGuid, gameObject.CharacterEquipment);

        if (_knownEntities.TryAdd(gameObject.UserGuid, gameObject))
        {
            AddObjectIdIndex(gameObject);
        }
    }

    public KeyValuePair<Guid, PlayerGameObject>? GetEntity(long objectId)
    {
        if (!_entityGuidsByObjectId.TryGetValue(objectId, out var entityGuid)
            || !_knownEntities.TryGetValue(entityGuid, out var entity)
            || entity.ObjectId != objectId)
        {
            RemoveObjectIdIndex(objectId, entityGuid);
            return null;
        }

        return new KeyValuePair<Guid, PlayerGameObject>(entityGuid, entity);
    }

    private void RemoveStaleLocalEntities(Guid currentLocalUserGuid)
    {
        foreach (var staleLocalEntity in _knownEntities
                     .Where(x => x.Key != currentLocalUserGuid && x.Value.ObjectSubType == GameObjectSubType.LocalPlayer)
                     .ToList())
        {
            if (_knownEntities.TryRemove(staleLocalEntity.Key, out _))
            {
                RemoveObjectIdIndex(staleLocalEntity.Value);
                Log.Information("Removed stale local entity after local player changed. RemovedGuid={RemovedGuid}, CurrentGuid={CurrentGuid}, Name={Name}", staleLocalEntity.Key, currentLocalUserGuid, staleLocalEntity.Value.Name);
            }
        }
    }

    public async Task SetCharacterEquipmentAsync(long objectId, CharacterEquipment equipment)
    {
        var entity = GetEntity(objectId);
        if (entity?.Value != null)
        {
            entity.Value.Value.CharacterEquipment = equipment;
            RememberCharacterEquipment(entity.Value.Key, equipment);

            if (entity.Value.Value.IsInParty)
            {
                await _trackingController?.PartyController?.UpdatePartyAsync()!;
            }
        }
        else
        {
            _tempCharacterEquipmentData.TryAdd(objectId, new CharacterEquipmentData
            {
                CharacterEquipment = equipment,
                TimeStamp = DateTime.UtcNow
            });
        }
    }

    public CharacterEquipment GetLastKnownCharacterEquipment(long objectId)
    {
        var entity = GetEntity(objectId);
        return entity.HasValue
            ? GetLastKnownCharacterEquipment(entity.Value)
            : null;
    }

    public CharacterEquipment GetLastKnownCharacterEquipment(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            return null;
        }

        var entity = _knownEntities
            .FirstOrDefault(knownEntity => string.Equals(
                knownEntity.Value.Name,
                playerName,
                StringComparison.OrdinalIgnoreCase));
        return entity.Value != null
            ? GetLastKnownCharacterEquipment(entity)
            : null;
    }

    public CharacterEquipment GetLastLocalCharacterEquipment()
    {
        var localEntity = GetLocalEntity();
        if (localEntity?.Value != null)
        {
            return GetLastKnownCharacterEquipment(localEntity.Value);
        }

        if (!LocalUserData.Guid.HasValue
            || !_lastKnownCharacterEquipment.TryGetValue(LocalUserData.Guid.Value, out var equipment))
        {
            return null;
        }

        return equipment.CreateSnapshot();
    }

    private CharacterEquipment GetLastKnownCharacterEquipment(KeyValuePair<Guid, PlayerGameObject> entity)
    {
        if (entity.Value.CharacterEquipment?.HasEquippedItems() == true)
        {
            RememberCharacterEquipment(entity.Key, entity.Value.CharacterEquipment);
            return entity.Value.CharacterEquipment.CreateSnapshot();
        }

        return _lastKnownCharacterEquipment.TryGetValue(entity.Key, out var equipment)
            ? equipment.CreateSnapshot()
            : null;
    }

    private void RememberCharacterEquipment(Guid userGuid, CharacterEquipment equipment)
    {
        if (userGuid == Guid.Empty || equipment?.HasEquippedItems() != true)
        {
            return;
        }

        _lastKnownCharacterEquipment[userGuid] = equipment.CreateSnapshot();
    }

    public void ResetTempCharacterEquipment()
    {
        foreach (var characterEquipment in _tempCharacterEquipmentData.ToArray())
        {
            if (Utilities.IsBlockingTimeExpired(characterEquipment.Value.TimeStamp, 30))
            {
                _tempCharacterEquipmentData.TryRemove(characterEquipment.Key, out _);
            }
        }
    }

    private void AddObjectIdIndex(PlayerGameObject entity)
    {
        if (entity?.ObjectId is { } objectId)
        {
            _entityGuidsByObjectId[objectId] = entity.UserGuid;
        }
    }

    private void RemoveObjectIdIndex(PlayerGameObject entity)
    {
        if (entity?.ObjectId is { } objectId)
        {
            RemoveObjectIdIndex(objectId, entity.UserGuid);
        }
    }

    private void RemoveObjectIdIndex(long objectId, Guid entityGuid)
    {
        if (entityGuid == Guid.Empty)
        {
            return;
        }

        var indexedEntity = new KeyValuePair<long, Guid>(objectId, entityGuid);
        _ = ((ICollection<KeyValuePair<long, Guid>>) _entityGuidsByObjectId).Remove(indexedEntity);
    }

    public KeyValuePair<Guid, PlayerGameObject>? GetLocalEntity() => _knownEntities?.ToArray().FirstOrDefault(x => x.Value.ObjectSubType == GameObjectSubType.LocalPlayer);

    public void RemoveEntitiesByLastUpdate(int withoutAnUpdateForMinutes)
    {
        foreach (var entity in _knownEntities.Where(x =>
                     x.Value.ObjectSubType != GameObjectSubType.LocalPlayer
                     && x.Value.Damage <= 0
                     && !IsEntityInParty(x.Key)
                     && new DateTime(x.Value.LastUpdate).AddMinutes(withoutAnUpdateForMinutes).Ticks < DateTime.UtcNow.Ticks))
        {
            if (_knownEntities.TryRemove(entity.Key, out var removedEntity))
            {
                RemoveObjectIdIndex(removedEntity);
            }
        }

        foreach (var entity in _knownEntities.Where(x => x.Value.ObjectSubType != GameObjectSubType.LocalPlayer))
        {
            RemoveObjectIdIndex(entity.Value);
            entity.Value.ObjectId = null;
        }
    }

    public KeyValuePair<Guid, PlayerGameObject> GetEntity(Guid guid)
    {
        return _knownEntities.TryGetValue(guid, out var entity)
            ? new KeyValuePair<Guid, PlayerGameObject>(guid, entity)
            : default;
    }

    public bool ExistEntity(Guid guid)
    {
        return _knownEntities.ContainsKey(guid);
    }

    public async Task AddToPartyAsync(Guid guid)
    {
        var entity = GetEntity(guid);
        if (entity.Value is { IsInParty: false })
        {
            entity.Value.IsInParty = true;
            await SetPartyMemberUiAsync();
            await _trackingController?.PartyController?.UpdatePartyAsync()!;
        }
    }

    public async Task RemoveFromPartyAsync(Guid? guid)
    {
        if (guid is { } notNullGuid)
        {
            if (notNullGuid == GetLocalEntity()?.Key)
            {
                await ResetPartyMemberAsync();
                await AddLocalEntityToPartyAsync();
            }
            else
            {
                var entity = GetEntity(notNullGuid);
                if (entity.Value != null)
                {
                    entity.Value.IsInParty = false;
                }
            }

            await SetPartyMemberUiAsync();
            await _trackingController?.PartyController?.UpdatePartyAsync()!;
        }
    }

    public async Task ResetPartyMemberAsync()
    {
        foreach (var partyEntities in _knownEntities.Where(x => x.Value.IsInParty))
        {
            partyEntities.Value.IsInParty = false;
        }

        await SetPartyMemberUiAsync();
        await _trackingController?.PartyController?.UpdatePartyAsync()!;
    }

    public async Task AddLocalEntityToPartyAsync()
    {
        var localEntity = GetLocalEntity();
        if (localEntity?.Value != null)
        {
            localEntity.Value.Value.IsInParty = true;
            await SetPartyMemberUiAsync();
            await _trackingController?.PartyController?.UpdatePartyAsync()!;
        }
    }

    public async Task SetPartyAsync(Dictionary<Guid, string> party)
    {
        await ResetPartyMemberAsync();

        foreach (var member in party)
        {
            if (!ExistEntity(member.Key) && GetLocalEntity()?.Key != member.Key)
            {
                AddEntity(new Entity
                {
                    UserGuid = member.Key,
                    Name = member.Value,
                    ObjectType = GameObjectType.Player,
                    ObjectSubType = GameObjectSubType.Player
                });
            }

            await AddToPartyAsync(member.Key);
        }

        await SetPartyMemberUiAsync();
        await _trackingController?.PartyController?.UpdatePartyAsync()!;
    }

    public bool IsEntityInParty(Guid guid)
    {
        return _knownEntities.TryGetValue(guid, out var entity) && entity.IsInParty;
    }
}

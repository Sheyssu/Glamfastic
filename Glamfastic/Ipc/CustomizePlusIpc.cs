using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Glamfastic.Ipc;

/// <summary>Talks to Customize+ through its IPC API (labels "CustomizePlus.*").</summary>
public sealed class CustomizePlusIpc
{
    private const int RequiredBreakingVersion = 6;

    // Error codes returned by Customize+.
    private const int Success = 0;
    private const int InvalidCharacter = 1;
    private const int ProfileNotFound = 3;
    private const int InvalidArgument = 4;

    private readonly ICallGateSubscriber<(int, int)> apiVersion;
    private readonly ICallGateSubscriber<IList<(Guid UniqueId, string Name, string VirtualPath, List<(string Name, ushort WorldId, byte CharacterType, ushort CharacterSubType)> Characters, int Priority, bool IsEnabled)>> getList;
    private readonly ICallGateSubscriber<Guid, int> enableProfile;
    private readonly ICallGateSubscriber<Guid, int> disableProfile;
    private readonly ICallGateSubscriber<Guid, string, ushort, int> addPlayerCharacter;
    private readonly ICallGateSubscriber<ushort, (int, Guid?)> getActiveProfile;

    private DateTime lastCheck = DateTime.MinValue;
    private bool available;

    public CustomizePlusIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(int, int)>("CustomizePlus.General.GetApiVersion");
        getList = pi.GetIpcSubscriber<IList<(Guid, string, string, List<(string, ushort, byte, ushort)>, int, bool)>>("CustomizePlus.Profile.GetList");
        enableProfile = pi.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.EnableByUniqueId");
        disableProfile = pi.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DisableByUniqueId");
        addPlayerCharacter = pi.GetIpcSubscriber<Guid, string, ushort, int>("CustomizePlus.Profile.AddPlayerCharacter");
        getActiveProfile = pi.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter");
    }

    public sealed record Profile(Guid Id, string Name, string Path, bool Enabled, List<(string Name, ushort WorldId)> Characters);

    public bool Available
    {
        get
        {
            if (DateTime.UtcNow - lastCheck < TimeSpan.FromSeconds(3))
                return available;
            lastCheck = DateTime.UtcNow;
            try
            {
                available = apiVersion.InvokeFunc().Item1 == RequiredBreakingVersion;
            }
            catch
            {
                available = false;
            }

            return available;
        }
    }

    public List<Profile> GetProfiles()
    {
        try
        {
            return getList.InvokeFunc()
                .Select(p => new Profile(p.UniqueId, p.Name, p.VirtualPath, p.IsEnabled,
                    p.Characters.Where(c => c.CharacterType == 1).Select(c => (c.Name, c.WorldId)).ToList()))
                .ToList();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Customize+: could not read profiles.");
            return new List<Profile>();
        }
    }

    /// <summary>
    /// Turns the profile on for your character. Profiles of other outfits get turned off first, so
    /// switching outfits switches profiles. If the profile isn't assigned to your character yet,
    /// your character gets added to it. Returns null on success, otherwise an error message.
    /// </summary>
    public string? ApplyProfile(Guid profileId, IEnumerable<Guid> otherOutfitProfiles, string playerName, ushort homeWorld)
    {
        try
        {
            var profiles = GetProfiles();
            var profile = profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile == null)
                return "That Customize+ profile doesn't exist anymore.";

            var others = otherOutfitProfiles.Where(id => id != profileId).ToHashSet();
            foreach (var other in profiles.Where(p => p.Enabled && others.Contains(p.Id)))
                disableProfile.InvokeFunc(other.Id);

            var assigned = profile.Characters.Any(c =>
                string.Equals(c.Name, playerName, StringComparison.OrdinalIgnoreCase)
                && (c.WorldId == homeWorld || c.WorldId == ushort.MaxValue));
            if (!assigned)
            {
                var addResult = addPlayerCharacter.InvokeFunc(profileId, playerName, homeWorld);
                if (addResult is not (Success or InvalidArgument))
                    Plugin.Log.Warning($"Customize+: could not add character to profile (code {addResult}).");
            }

            var result = enableProfile.InvokeFunc(profileId);
            if (result != Success)
                return result == ProfileNotFound
                    ? "That Customize+ profile doesn't exist anymore."
                    : $"Customize+ says: error {result}";

            var (activeResult, activeId) = getActiveProfile.InvokeFunc(0);
            if (activeResult == Success && activeId is { } id && id != profileId)
            {
                var name = profiles.FirstOrDefault(p => p.Id == id)?.Name ?? "another profile";
                return $"Customize+ still uses \"{name}\" on your character (it has a higher priority).";
            }

            if (activeResult == InvalidCharacter)
                Plugin.Log.Debug("Customize+: could not check the active profile (invalid character).");

            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Customize+: could not apply profile.");
            return "Customize+ is not reachable.";
        }
    }
}

using BalticDrive.Core;
using BalticDrive.OnFoot;

namespace BalticDrive;

/// <summary>Trying out the studio's generators on foot (D158): F11 the next gun from NoorArmory, Shift+F11 the next body from AvatarLab.</summary>
public partial class Main
{
	private int _trialGun = -1, _trialBody = -1;

	/// <summary>The next NoorArmory gun in your hands; after the last, empty hands. 1 to 3 give you the game's own as ever.</summary>
	public bool NextTrialGun()
	{
		if (!OnFoot || _walker is not { Dead: false } w || WeaponDef.Trials.Length == 0) return false;
		_trialGun = (_trialGun + 1) % (WeaponDef.Trials.Length + 1);
		var def = _trialGun < WeaponDef.Trials.Length ? WeaponDef.Trials[_trialGun] : null;
		w.Guns.Take(def);
		ShowNote(def != null ? Lang.T("n.trial_gun", def.Name) : Lang.T("n.trial_gun_none"), 5);
		return true;
	}

	/// <summary>The next AvatarLab body is you; after the last, yourself again. While it lasts, new bandits come from there too.</summary>
	public bool NextTrialBody()
	{
		if (!OnFoot || _walker is not { Dead: false } w) return false;
		_trialBody = (_trialBody + 1) % (PlayerLook.Avatars.Length + 1);
		PlayerLook.Trying = _trialBody < PlayerLook.Avatars.Length ? PlayerLook.Avatars[_trialBody] : null;
		w.Redress();
		ShowNote(PlayerLook.Trying is { } t ? Lang.T("n.trial_body", t.Replace('_', ' ')) : Lang.T("n.trial_body_none"), 5);
		return true;
	}
}

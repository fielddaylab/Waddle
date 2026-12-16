using Firebase;
using Firebase.Analytics;
using UnityEngine;
//using FieldDay;
using System.Globalization;
using System.Text;
using BeauUtil;
using FieldDay;
using System;
using System.Security.Cryptography;
using Waddle;
using System.Runtime.InteropServices;
using System.Collections;

//[System.Serializable]
[StructLayout(LayoutKind.Sequential)]
public struct LogGazeData
{
    public unsafe fixed float pos[3];
    public unsafe fixed float rot[4];

    public void Write(Vector3 pos, Quaternion rot) {
        unsafe {
            fixed(float* pPos = this.pos) {
                *(Vector3*) pPos = pos;
            }
            fixed (float* pRot = this.rot) {
                *(Quaternion*) pRot = rot;
            }
        }
    }
	
	/*public void WritePos(Vector3 pos) {
		unsafe {
            fixed(float* pPos = this.pos) {
                *(Vector3*) pPos = pos;
            }
        }
	}*/
}

public static class RunMode {
  public enum ApplicationRunMode {
    Device,
    Editor,
    Simulator
  }
  public static ApplicationRunMode Current {
    get {
      #if UNITY_EDITOR
      return UnityEngine.Device.Application.isEditor && !UnityEngine.Device.Application.isMobilePlatform ? ApplicationRunMode.Editor : ApplicationRunMode.Simulator;
      #else
      return ApplicationRunMode.Device;
      #endif
    }
  }
}

public class PenguinAnalytics : Singleton<PenguinAnalytics>
{
	public static bool FirebaseEnabled { get; set; }
    public static int logVersion = 11;
    
	static string _DB_NAME = "PENGUINS";

    [NonSerialized] float seconds_at_start = 0f;
	
	OGD.OGDLog _ogdLog;
	
	[SerializeField]
	OGD.FirebaseConsts _firebase;

	[SerializeField]
	bool _loggingEnabled = true;

    [NonSerialized] int _numPebblesCollected = 0;

    // OGD 1.0 enrichment state
    [NonSerialized] int m_SessionCount = 0;           // player_history
    [NonSerialized] int m_NestsCompleted = 0;         // player_history
    [NonSerialized] int m_RocksPlacedTotal = 0;       // player_history

    // OGD 1.0 game_segment state. All three are read by SetGameSegment().
    [NonSerialized] string m_SegmentMode = null;      // game_segment.mode
    [NonSerialized] string m_SegmentRegion = null;    // game_segment.region
    [NonSerialized] string m_SegmentActivity = null;  // game_segment.activity

    [NonSerialized] int _viewportDataCount = 0;
    const int MAX_VIEWPORT_DATA = 36;
    LogGazeData[] _viewportData = new LogGazeData[MAX_VIEWPORT_DATA];
	LogGazeData[] _leftHandData = new LogGazeData[MAX_VIEWPORT_DATA];
	LogGazeData[] _rightHandData = new LogGazeData[MAX_VIEWPORT_DATA];

    StringBuilder m_GazeBuilder = new StringBuilder(2048);
	StringBuilder m_WaddlePosBuilder = new StringBuilder(128);
    StringBuilder m_WaddlePosOldBuilder = new StringBuilder(128);
	StringBuilder m_RotBuilder = new StringBuilder(128);
	StringBuilder m_PosBuilder = new StringBuilder(128);
	
	[NonSerialized] private string m_HardwareId;

    public void StartAnalytics()
    {
        m_HardwareId = GenerateHardwareId();

        //Debug.Log("Starting analytics");
		OGD.OGDLogConsts c = new OGD.OGDLogConsts();
		c.AppId = _DB_NAME;
		c.AppVersion = UnityEngine.Application.version;
		c.ClientLogVersion = logVersion;
		_ogdLog = new OGD.OGDLog(c);

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
		
		if(RunMode.Current != RunMode.ApplicationRunMode.Device) {
			_loggingEnabled = false;
		}
		
		_ogdLog.UseFirebase(_firebase);
        //_ogdLog.SetDebug(true);
    }
	
	void OnDestroy()
	{
		if(_ogdLog != null)
		{
			_ogdLog.Dispose();
			_ogdLog = null;
		}
	}

    private void LogGazeGameState()
    {
        Vector3 pos;
        Quaternion quat;
        PenguinPlayer.Instance.GetGaze(out pos, out quat);
		m_PosBuilder.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append("]");
		m_RotBuilder.Clear().Append("[").AppendNoAlloc(quat.x, 3).Append(',').AppendNoAlloc(quat.y, 3).Append(',').AppendNoAlloc(quat.z, 3).Append(',').AppendNoAlloc(quat.w, 3).Append("]");
		
        _ogdLog.GameStateParam("pos", m_PosBuilder.ToString());
        _ogdLog.GameStateParam("rot", m_RotBuilder.ToString());
		
		LogCurrentRegion();
    }
	
	private void LogCurrentRegion()
	{
		//_ogdLog.GameStateParam("current_region", PenguinPlayer.Instance.CurrentRegion);
	}

    #region Logging
	
	public void SetUserID(int code)
	{
		if(_loggingEnabled)
		{
			_ogdLog.SetUserId(code.ToString());
		}
	}
	
	void SetGameState()
	{
		bool hasRock=false;
		PlayerBeakState pbs = Game.SharedState.Get<PlayerBeakState>();
		if(pbs != null)
		{
			if(pbs.HoldingPebble != null)
			{
				hasRock = true;
			}
		}
		
		_ogdLog.BeginGameState();
		_ogdLog.GameStateParam("seconds_from_launch", UnityEngine.Time.time-seconds_at_start);
		_ogdLog.GameStateParam("has_rock", hasRock);
		LogGazeGameState();
		_ogdLog.SubmitGameState();
	}

	// OGD 1.0 game_segment: where the player is in the experience -- the mode,
	// the spatial region, and the activity under way.
	//
	// HISTORY. region and activity were dropped in the enrichment round to get
	// under the 20% data-growth gate: {mode, region, activity} measured +27.56%
	// and {mode, region} +20.36%, against a +15.02% plan that kept mode alone.
	// On 2026-12-16 David relaxed that gate -- "add whatever fields are needed
	// to get a good log" -- so both are restored and the cost is reported
	// rather than enforced.
	//
	// These are genuinely NEW per-event information, not a duplicate: Waddle's
	// game_state carries only seconds_from_launch, has_rock, pos and rot
	// (SetGameState above; the one region line in LogCurrentRegion is commented
	// out), so without this the region and activity were knowable only by
	// replaying enter_region/exit_region and activity_begin/activity_end in
	// order and carrying the state forward by hand.
	//
	// Null fields are omitted rather than sent as "null", so an event outside
	// any region or activity pays nothing for them.
	void SetGameSegment()
	{
		if(m_SegmentMode == null && m_SegmentRegion == null && m_SegmentActivity == null)
		{
			return;
		}

		_ogdLog.BeginGameSegment();
		if(m_SegmentMode != null)
		{
			_ogdLog.GameSegmentParam("mode", m_SegmentMode);
		}
		if(m_SegmentRegion != null)
		{
			_ogdLog.GameSegmentParam("region", m_SegmentRegion);
		}
		if(m_SegmentActivity != null)
		{
			_ogdLog.GameSegmentParam("activity", m_SegmentActivity);
		}
		_ogdLog.SubmitGameSegment();
	}

	// Kept for the existing call sites, which know the mode and nothing else.
	void SetGameSegment(string mode)
	{
		if(mode == null)
		{
			return;
		}

		m_SegmentMode = mode;
		SetGameSegment();
	}

	// OGD 1.0 player_history: cumulative counters the player cannot read off the
	// screen. Under schema v1.0 this module sends player_history in the upload
	// header once per request (OGDLog.BuildUploadHeader), not per event, so it is
	// cheap -- measured at +4.01% for this game.
	void SetPlayerHistory()
	{
		_ogdLog.BeginUserData();
		_ogdLog.UserDataParam("sessions", m_SessionCount);
		_ogdLog.UserDataParam("nests_done", m_NestsCompleted);
		_ogdLog.UserDataParam("rocks_total", m_RocksPlacedTotal);
		_ogdLog.SubmitUserData();
	}
	
	
	public void LogSurveyCode(int code)
    {
		if(_loggingEnabled)
		{
			SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.Meta.ProfileIdentity.Login, "survey_code");
			_ogdLog.EventParam("survey_code_number", code);
            _ogdLog.SubmitEvent();
		}
	}
	
	public void LogApplicationStart()
	{
        if(_loggingEnabled)
		{
            seconds_at_start = UnityEngine.Time.time;
			
            _ogdLog.BeginGameState();
            _ogdLog.GameStateParam("seconds_from_launch", UnityEngine.Time.time-seconds_at_start);
			
			Vector3 pos = Vector3.zero;
			Quaternion quat = Quaternion.identity;
			
			m_PosBuilder.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			m_RotBuilder.Clear().Append("[").AppendNoAlloc(quat.x, 3).Append(',').AppendNoAlloc(quat.y, 3).Append(',').AppendNoAlloc(quat.z, 3).Append(',').AppendNoAlloc(quat.w, 3).Append("]");
			
			_ogdLog.GameStateParam("pos", m_PosBuilder.ToString());
			_ogdLog.GameStateParam("rot", m_RotBuilder.ToString());
			
			_ogdLog.SubmitGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.SessionLifecycle.SessionStarted, "session_start");
            _ogdLog.SubmitEvent();
        }
		/*if (FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventLevelStart, new Parameter(FirebaseAnalytics.ParameterLevelName, "antarctica"), new Parameter("start", UnityEngine.Time.time-seconds_at_start));
                //new Parameter("app_version", logVersion));
        }	*/
	}
	
	public long GetSessionID()
	{
		if(_ogdLog != null)
		{
			return _ogdLog.GetSessionId();
		}
		
		return 0L;
	}
	
	public void LogStartGame()
	{
        if(_loggingEnabled)
		{
            _numPebblesCollected = 0;
            m_SessionCount++;
            
			SetGameState();
			SetPlayerHistory();
            _ogdLog.ResetSessionId();
			
			long sessionID = _ogdLog.GetSessionId();
			UnityEngine.Random.seed = (int)sessionID;
			RNG.Instance = new System.Random((int)sessionID);
			
			//RNG.Instance.
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.SessionLifecycle.SessionReset, "device_identifier");
            _ogdLog.EventParam("hardware_uuid", m_HardwareId);
            _ogdLog.SubmitEvent();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.SessionLifecycle.SessionStarted, "session_start");
			_ogdLog.EventParam("random_seed", (int)sessionID);
            _ogdLog.SubmitEvent();
        }
		/*if (FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventLevelStart, new Parameter(FirebaseAnalytics.ParameterLevelName, "antarctica"), new Parameter("start", UnityEngine.Time.time-seconds_at_start));
                //new Parameter("app_version", logVersion));
        }	*/
	}
	
	public void LogEndGame()
	{
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.SessionLifecycle.SessionEnded, "end");
            _ogdLog.SubmitEvent();

        }
		/*if (FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventLevelStart, new Parameter(FirebaseAnalytics.ParameterLevelName, "antarctica"), new Parameter("start", UnityEngine.Time.time-seconds_at_start));
                //new Parameter("app_version", logVersion));
        }	*/
	}

    public void LogHeadsetOn()
    {
		if(_loggingEnabled)
		{
            //seconds_at_start = UnityEngine.Time.time;
            SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.Meta.ApplicationLifecycle.ApplicationForegrounded, "headset_on");
			_ogdLog.SubmitEvent();

		}

        /*if(FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventScreenView, FirebaseAnalytics.ParameterValue, "headset_on");
        }*/
    }
	
	public void LogHeadsetOff()
    {
		if(_loggingEnabled)
		{
			SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.Meta.ApplicationLifecycle.ApplicationBackgrounded, "headset_off");
			_ogdLog.SubmitEvent();

		}
        /*if(FirebaseEnabled)
        {
            seconds_at_start = UnityEngine.Time.time;
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventScreenView, FirebaseAnalytics.ParameterValue, "headset_on");
        }*/
    }


    public void LogLanguageSelected(string language)
    {
		if(_loggingEnabled)
		{
            SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.Meta.SettingsConfiguration.ChangeSetting, "language_selected");
			_ogdLog.EventParam("language", language);
			_ogdLog.SubmitEvent();
		}
        /*if(FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventSelectItem, new Parameter("language_selected", language), new Parameter("seconds_at_start", UnityEngine.Time.time-seconds_at_start));
        }*/
    }

    public void LogObjectAssigned(string obj)
    {
		if(_loggingEnabled)
		{
            SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.Simulation.Assign, "object_assigned");
			_ogdLog.EventParam("object", obj);
			_ogdLog.SubmitEvent();

        }
        /*if(FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventSelectItem, new Parameter("object_assigned", obj), new Parameter("seconds_at_start", UnityEngine.Time.time-seconds_at_start));
        }*/
    }
	
    public void LogBeginMode(string mode)
	{
		if(_loggingEnabled)
		{
			SetGameSegment(mode);
			SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.GlobalGameplaySegments.StartGlobalSegment, "game_start");
			_ogdLog.EventParam("mode", mode);
			_ogdLog.SubmitEvent();
		}
	}


	public void LogOpenMenu()
	{
		if(_loggingEnabled)
		{
			SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.Meta.MenuApplicationNavigation.OpenMainMenu, "open_menu");
			_ogdLog.SubmitEvent();
		}
	}
	
	public void LogCloseMenu()
	{
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.MenuApplicationNavigation.CloseMainMenu, "close_menu");
            _ogdLog.SubmitEvent();
        }
	}
	
	public void LogSelectMenu(string item)
	{
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.MenuApplicationNavigation.SelectMenuOption, "select_menu_item");
            _ogdLog.EventParam("item", item);
            _ogdLog.SubmitEvent();
        }
	}
	
    public void LogObjectSelected(string obj)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.SelectObject, "object_selected");
            _ogdLog.EventParam("gaze_point_name", obj);
            _ogdLog.SubmitEvent();
        }
       /* if(FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventSelectItem, new Parameter("gaze_point_name", obj), new Parameter("seconds_at_start", UnityEngine.Time.time-seconds_at_start));
        }*/
    }

    public void LogSceneChanged(string scene)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Meta.LoadingApplicationTransitions.CompleteApplicationTransition, "scene_change");
            _ogdLog.EventParam("scene_name", scene);
            _ogdLog.SubmitEvent();
        }

        /*if (FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventLevelStart, new Parameter(FirebaseAnalytics.ParameterLevelName, scene), new Parameter("seconds_at_start", UnityEngine.Time.time-seconds_at_start));
                //new Parameter("app_version", logVersion));
        }*/	
    }

    public void LogAudioStarted(string clip)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.NarrativeCommunication.Dialog.StartDialog, "script_audio_started");
            _ogdLog.EventParam("clip_identifier", clip);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogAudioComplete(string clip)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.NarrativeCommunication.Dialog.CompleteDialog, "script_audio_complete");
            _ogdLog.EventParam("clip_identifier", clip);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogCaption(string caption)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.NarrativeCommunication.Dialog.StartDialog, "script_audio_started");
            _ogdLog.EventParam("caption", caption);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogObjectDisplayed(bool hasIndicator, string obj, Vector3 pos, Quaternion rot)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.EntityResourceChanges.CreateEntity, "new_object_displayed");
            _ogdLog.EventParam("has_the_indicator", hasIndicator);
            _ogdLog.EventParam("object", obj);

			m_PosBuilder.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			m_RotBuilder.Clear().Append("[").AppendNoAlloc(rot.x, 3).Append(',').AppendNoAlloc(rot.y, 3).Append(',').AppendNoAlloc(rot.z, 3).Append(',').AppendNoAlloc(rot.w, 3).Append("]");
			
			_ogdLog.GameStateParam("pos", m_PosBuilder.ToString());
			_ogdLog.GameStateParam("rot", m_RotBuilder.ToString());
            _ogdLog.SubmitEvent();
        }
    }

    public void LogEatFish(Vector3 pos, Quaternion rot)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.ResourceManagement.Collect, "eat_fish");
            _ogdLog.SubmitEvent();
        }
    }
	
    public void LogPeckRock(string name, Vector3 pos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder s = new StringBuilder(128);
			s.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.UseObject, "peck_rock");
            _ogdLog.EventParam("rock_id", name);
			_ogdLog.EventParam("rock_pos", s.ToString());
            _ogdLog.SubmitEvent();
        }
    }
	
	public void LogPeckNest(string name, Vector3 pos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder s = new StringBuilder(128);
			s.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.UseObject, "peck_nest");
            _ogdLog.EventParam("nest_id", name);
			_ogdLog.EventParam("nest_pos", s.ToString());
            _ogdLog.SubmitEvent();
        }
    }

	public void LogPeckPenguin(string name, Vector3 pos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder s = new StringBuilder(128);
			s.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.UseObject, "peck_penguin");
            _ogdLog.EventParam("penguin_id", name);
			_ogdLog.EventParam("penguin_pos", s.ToString());
            _ogdLog.SubmitEvent();
        }
    }

	public void LogPeckSkua(string name, Vector3 pos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder s = new StringBuilder(128);
			s.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.Combat.InitiateAttack, "peck_skua");
            _ogdLog.EventParam("skua_id", name);
			_ogdLog.EventParam("skua_pos", s.ToString());
            _ogdLog.SubmitEvent();
        }
    }
	
	public void LogStandOnRock(string name, Vector3 pos)
	{
		if(_loggingEnabled)
		{
			//Debug.Log("Standing on rock");
			
			SetGameState();
			
			StringBuilder s = new StringBuilder(128);
			s.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.Navigation.SnapToLocation, "stand_on_rock");
            _ogdLog.EventParam("rock_id", name);
			_ogdLog.EventParam("rock_pos", s.ToString());
            _ogdLog.SubmitEvent();
        }
	}
	
	public void LogStandOnNest(string name, Vector3 pos)
	{
		if(_loggingEnabled)
		{
			//Debug.Log("Standing on nest");
			
			SetGameState();
			
			StringBuilder s = new StringBuilder(128);
			s.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append(',').Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.Navigation.SnapToLocation, "stand_on_nest");
            _ogdLog.EventParam("nest_id", name);
			_ogdLog.EventParam("nest_pos", s.ToString());
            _ogdLog.SubmitEvent();
        }
	}
	
    public void LogPickupRock(Vector3 pos, Quaternion rot)
    {
        if(_loggingEnabled)
		{
            _numPebblesCollected++;
			
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PuzzleConstructedResponse.PickUpObject, "pickup_rock");
            _ogdLog.EventParam("total_picked_up", _numPebblesCollected);
            _ogdLog.SubmitEvent();
        }
    }


    public void LogPushSnowball(Vector3 pos, Quaternion rot)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PuzzleConstructedResponse.ModifyObject, "push_snowball");
            _ogdLog.SubmitEvent();
        }
    }

    public void LogNestComplete()
    {
        if(_loggingEnabled)
		{
			m_NestsCompleted++;
			SetPlayerHistory();
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.NonExclusiveSegments.EndSegmentQuestObjective, "nest_complete");
            _ogdLog.SubmitEvent();
        }
    }
	
	public void LogPlaceRock(int numRocks)
	{
		if(_loggingEnabled)
		{
			m_RocksPlacedTotal++;
			SetPlayerHistory();
			SetGameState();
			
			_ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PuzzleConstructedResponse.PlaceObjectValid, "place_rock");
			_ogdLog.EventParam("rock_count", numRocks+1);
			_ogdLog.EventParam("percent_complete", (float)(numRocks+1f)/4f);
			_ogdLog.SubmitEvent();
		}
	}

    public void LogMenuAppeared()
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.InGameInterfaceState.DisplayInterfaceElement, "menu_appeared");
            _ogdLog.SubmitEvent();
        }
    }

    public void LogChimes(string whichChime)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.SystemSignaling.StartSystemSignal, "ring_chime");
            _ogdLog.EventParam("note_played", whichChime);
            _ogdLog.SubmitEvent();
        }
    }
	
	public void LogBubblePop(int bubbleID, float timing)
	{
		if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.ActivateObject, "bubble_pop");
            _ogdLog.EventParam("object_id", bubbleID);
			_ogdLog.EventParam("timing_error", timing);
            _ogdLog.SubmitEvent();
        }
	}
    
    public void LogBubbleAppeared(int bubbleID, Vector3 pos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.InGameInterfaceState.DisplayInterfaceElement, "bubble_appeared");
            _ogdLog.EventParam("object_id", bubbleID);
            _ogdLog.EventParam("posX", pos.x);
            _ogdLog.EventParam("posY", pos.y);
            _ogdLog.EventParam("posZ", pos.z);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogBubbleDisappeared(int bubbleID)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.InGameInterfaceState.HideInterfaceElement, "bubble_expired");
            _ogdLog.EventParam("object_id", bubbleID);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogPinFell()
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.EntityResourceChanges.TransformEntity, "penguin_pin_fell");
            _ogdLog.SubmitEvent();
        }
    }

    public void LogFlipperBashSkua(string skuaID, bool right, Vector3 skuaPos, Vector3 penguinPos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder sPos = new StringBuilder(128);
			sPos.Clear().Append("[").AppendNoAlloc(skuaPos.x, 3).Append(',').AppendNoAlloc(skuaPos.y, 3).Append(',').AppendNoAlloc(skuaPos.z, 3).Append("]");
            
			StringBuilder pPos = new StringBuilder(128);
			pPos.Clear().Append("[").AppendNoAlloc(penguinPos.x, 3).Append(',').AppendNoAlloc(penguinPos.y, 3).Append(',').AppendNoAlloc(penguinPos.z, 3).Append("]");
            
			
			_ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.Combat.InitiateAttack, "flipper_bash_skua");
            _ogdLog.EventParam("skua_id", skuaID);
			_ogdLog.EventParam("skua_pos", sPos.ToString());
			_ogdLog.EventParam("penguin_pos", pPos.ToString());

			_ogdLog.EventParam("hand", right ? "RIGHT" : "LEFT");
			//_ogdLog.EventParam("rightFlipper", right);
            _ogdLog.SubmitEvent();
        }
    }

	public void LogFlipperBashRock(string rockID, bool right, Vector3 rockPos, Vector3 penguinPos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder sPos = new StringBuilder(128);
			sPos.Clear().Append("[").AppendNoAlloc(rockPos.x, 3).Append(',').AppendNoAlloc(rockPos.y, 3).Append(',').AppendNoAlloc(rockPos.z, 3).Append("]");
            
			//StringBuilder pPos = new StringBuilder(128);
			//pPos.Clear().Append("[").AppendNoAlloc(penguinPos.x, 3).Append(',').AppendNoAlloc(penguinPos.y, 3).Append(',').AppendNoAlloc(penguinPos.z, 3).Append("]");
            
			
			_ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.UseObject, "flipper_bash_rock");
            _ogdLog.EventParam("rock_id", rockID);
			_ogdLog.EventParam("rock_pos", sPos.ToString());
			//_ogdLog.EventParam("penguin_pos", pPos.ToString());
			
			_ogdLog.EventParam("hand", right ? "RIGHT" : "LEFT");
            _ogdLog.SubmitEvent();
        }
    }
	
	public void LogFlipperBashPenguin(string penguinID, bool right, Vector3 penguinPos, Vector3 playerPos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder sPos = new StringBuilder(128);
			sPos.Clear().Append("[").AppendNoAlloc(penguinPos.x, 3).Append(',').AppendNoAlloc(penguinPos.y, 3).Append(',').AppendNoAlloc(penguinPos.z, 3).Append("]");
            
			//StringBuilder pPos = new StringBuilder(128);
			//pPos.Clear().Append("[").AppendNoAlloc(penguinPos.x, 3).Append(',').AppendNoAlloc(penguinPos.y, 3).Append(',').AppendNoAlloc(penguinPos.z, 3).Append("]");
            
			
			_ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.UseObject, "flipper_bash_penguin");
            _ogdLog.EventParam("penguin_id", penguinID);
			_ogdLog.EventParam("penguin_pos", sPos.ToString());
			//_ogdLog.EventParam("penguin_pos", pPos.ToString());
			
			_ogdLog.EventParam("hand", right ? "RIGHT" : "LEFT");
            _ogdLog.SubmitEvent();
        }
    }
	
	public void LogFlipperBashNest(string nestID, bool right, Vector3 nestPos, Vector3 penguinPos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
			StringBuilder sPos = new StringBuilder(128);
			sPos.Clear().Append("[").AppendNoAlloc(nestPos.x, 3).Append(',').AppendNoAlloc(nestPos.y, 3).Append(',').AppendNoAlloc(nestPos.z, 3).Append("]");
            
			//StringBuilder pPos = new StringBuilder(128);
			//pPos.Clear().Append("[").AppendNoAlloc(penguinPos.x, 3).Append(',').AppendNoAlloc(penguinPos.y, 3).Append(',').AppendNoAlloc(penguinPos.z, 3).Append("]");
            
			
			_ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.UseObject, "flipper_bash_nest");
            _ogdLog.EventParam("nest_id", nestID);
			_ogdLog.EventParam("nest_pos", sPos.ToString());
			//_ogdLog.EventParam("penguin_pos", pPos.ToString());
			
			_ogdLog.EventParam("hand", right ? "RIGHT" : "LEFT");
            _ogdLog.SubmitEvent();
        }
    }
	
    public void LogSkuaSpawned(string skuaID, Vector3 pos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.EntityResourceChanges.CreateEntity, "skua_spawn");
            _ogdLog.EventParam("object_id", skuaID);
            _ogdLog.EventParam("posX", pos.x);
            _ogdLog.EventParam("posY", pos.y);
            _ogdLog.EventParam("posZ", pos.z);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogSkuaMove(string skuaID, Vector3 pos, Vector3 toPos)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.MovementSpatialChange.StartEntityMovement, "skua_move");
            _ogdLog.EventParam("object_id", skuaID);
            _ogdLog.EventParam("from_posX", pos.x);
            _ogdLog.EventParam("from_posY", pos.y);
            _ogdLog.EventParam("from_posZ", pos.z);
            _ogdLog.EventParam("to_posX", toPos.x);
            _ogdLog.EventParam("to_posY", toPos.y);
            _ogdLog.EventParam("to_posZ", toPos.z);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogMatingDanceIndicator(float percent)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.InGameInterfaceState.UpdateInterfaceElement, "mating_dance_indicator_updated");
            _ogdLog.EventParam("percent_full", percent);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogEggTimer(float timeRemaining)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.InGameInterfaceState.UpdateInterfaceElement, "egg_hatch_indicator_updated");
            _ogdLog.EventParam("time_remaining", timeRemaining);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogEggHatched()
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.EntityResourceChanges.CreateEntity, "egg_hatched");
            _ogdLog.SubmitEvent();
        }
    }
    
    public void LogEggReturn()
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.ResourceManagement.Collect, "egg_recovered");
            _ogdLog.SubmitEvent();
        }
    }


    public void LogEggLost(string whichSkua)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.ResourceManagement.LoseResource, "egg_lost");
            _ogdLog.EventParam("object_id", whichSkua);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogBeginMode(int mode)
    {
        if(_loggingEnabled)
		{
			// 0 = Show Mode, 1 = Home mode, 2 = research mode
			SetGameSegment(mode == 0 ? "SHOW" : (mode == 1 ? "HOME" : "RESEARCH"));
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.ExclusiveTopologicalSegments.StartSegmentLevel, "begin_mode");
            _ogdLog.EventParam("mode", mode);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogEnterRegion(string region_name)
    {
        if(_loggingEnabled)
		{
			// game_segment tracks the region the player is now in.
			m_SegmentRegion = region_name;
			SetGameSegment();
			SetGameState();
			
            //0 = Show Mode, 1 = Home mode
            _ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.SpatialRegions.EnterRegion, "enter_region");
            _ogdLog.EventParam("region_name", region_name);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogExitRegion(string region_name)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            //0 = Show Mode, 1 = Home mode
            _ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.SpatialRegions.ExitRegion, "exit_region");
            _ogdLog.EventParam("region_name", region_name);
            _ogdLog.SubmitEvent();

			// The exit event itself still belongs to the region being left, so
			// clear game_segment.region only AFTER it is submitted.
			if(m_SegmentRegion == region_name)
			{
				m_SegmentRegion = null;
				SetGameSegment();
			}
        }
    }

    public void LogActivityBegin(string activity)
    {
        if(_loggingEnabled)
		{
			// game_segment tracks the activity now under way.
			m_SegmentActivity = activity;
			SetGameSegment();
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.NonExclusiveSegments.StartSegmentQuestObjective, "activity_begin");
            _ogdLog.EventParam("activity_name", activity);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogActivityEnd(string activity)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.Segmentation.NonExclusiveSegments.EndSegmentQuestObjective, "activity_end");
            _ogdLog.EventParam("activity_name", activity);
            _ogdLog.SubmitEvent();

			// As with exit_region: the end event still belongs to the activity.
			if(m_SegmentActivity == activity)
			{
				m_SegmentActivity = null;
				SetGameSegment();
			}
        }
    }

    public void LogTimerBegin(float timeLength)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.SimulationExecution.StartSimulation, "global_timer_begin");
            _ogdLog.EventParam("time_remaining", timeLength);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogTimerPause(float timeLength)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.SimulationExecution.PauseSimulation, "global_timer_pause");
            _ogdLog.EventParam("time_remaining", timeLength);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogTimerUnpause(float timeLength)
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.SimulationExecution.ResumeSimulation, "global_timer_unpause");
            _ogdLog.EventParam("time_remaining", timeLength);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogTimerExpired()
    {
        if(_loggingEnabled)
		{
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.SystemAction.SimulationExecution.TerminateSimulation, "global_timer_expired");
            _ogdLog.SubmitEvent();
        }
    }

    public void LogMove(Vector3 oldPos, Vector3 pos, Quaternion gaze, int object_id, PlayerMovementSource source)
    {
        if(_loggingEnabled)
		{
            SetGameState();
			
			m_WaddlePosBuilder.Clear().Append("[").AppendNoAlloc(pos.x, 3).Append(',').AppendNoAlloc(pos.y, 3).Append(',').AppendNoAlloc(pos.z, 3).Append("]");
			m_WaddlePosOldBuilder.Clear().Append("[").AppendNoAlloc(oldPos.x, 3).Append(',').AppendNoAlloc(oldPos.y, 3).Append(',').AppendNoAlloc(oldPos.z, 3).Append("]");
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.Navigation.StartMovement, "player_waddle");
            _ogdLog.EventParam("object_id", object_id);     //left or right waddle (0 or 1)
			
            _ogdLog.EventParam("pos_old", m_WaddlePosOldBuilder.ToString());
            _ogdLog.EventParam("pos_new", m_WaddlePosBuilder.ToString());
            _ogdLog.EventParam("source", source == PlayerMovementSource.Button ? "button" : "waddle");
            _ogdLog.SubmitEvent();
        }
    }

	public unsafe bool LogGaze(Vector3 p, Quaternion q, uint gazeLogFrameCount, bool sendToServer=false)//, string scene)
	{
		if(_loggingEnabled)
		{
			if(_viewportDataCount < MAX_VIEWPORT_DATA)
			{
                _viewportData[_viewportDataCount].Write(p, q);
                //_viewportData[_viewportDataCount].rot = (q.x.ToString("F3")+","+q.y.ToString("F3")+","+q.z.ToString("F3")+","+q.w.ToString("F3"));
				
				Vector3 leftPos = Vector3.zero;
				Quaternion leftRot;
				
				PenguinPlayer.Instance.GetHandTransform(true, out leftPos, out leftRot);
                _leftHandData[_viewportDataCount].Write(leftPos, leftRot);
				
				Vector3 rightPos;
                Quaternion rightRot;
				
				PenguinPlayer.Instance.GetHandTransform(false, out rightPos, out rightRot);
                _rightHandData[_viewportDataCount].Write(rightPos, rightRot);

				_viewportDataCount++;
			}
			else
			{
				sendToServer = true;
			}

            if(sendToServer)
            {
                WriteGazeData(m_GazeBuilder, "gaze_data_package", _viewportData, _viewportDataCount);
                //Debug.Log(gazeLogFrameCount);
                //Debug.Log(_viewportDataCount);
                //Debug.Log(m_GazeBuilder);
                SetGameState();
                _ogdLog.Log("viewport_data", m_GazeBuilder);

                WriteGazeData(m_GazeBuilder, "left_hand_data_package", _leftHandData, _viewportDataCount);
				SetGameState();
                //Debug.Log(m_GazeBuilder);
                _ogdLog.Log("left_hand_data", m_GazeBuilder);

                WriteGazeData(m_GazeBuilder, "right_hand_data_package", _rightHandData, _viewportDataCount);
				SetGameState();
                //Debug.Log(m_GazeBuilder);
                _ogdLog.Log("right_hand_data", m_GazeBuilder);

                _viewportDataCount = 0;
				return true;
            }
		}
		
		return false;
		/*if (FirebaseEnabled)
        {
            FirebaseAnalytics.LogEvent(FirebaseAnalytics.EventLevelStart, new Parameter(FirebaseAnalytics.ParameterLevelName, "antarctica"), new Parameter("start", UnityEngine.Time.time-seconds_at_start));
                //new Parameter("app_version", logVersion));
        }	*/
	}

    static private unsafe void WriteGazeData(StringBuilder sb, string paramName, LogGazeData[] data, int count) {
        sb.Clear().Append("{\"").Append(paramName).Append("\":\"[");
        if (count > 0) {
            for (int i = 0; i < count; i++) {
                AppendGazeFrame(sb, data[i]);
                sb.Append(',');
            }
        }
        sb.Length--; // eliminate last comma
        sb.Append("]\"}");
    }

    static private unsafe void AppendGazeFrame(StringBuilder sb, LogGazeData data) {
        sb.Append("{\\\"pos\\\":[").AppendNoAlloc(data.pos[0], 3).Append(',').AppendNoAlloc(data.pos[1], 3).Append(',').AppendNoAlloc(data.pos[2], 3).Append(']')
            .Append(",\\\"rot\\\":[").AppendNoAlloc(data.rot[0], 3).Append(',').AppendNoAlloc(data.rot[1], 3).Append(',').AppendNoAlloc(data.rot[2], 3).Append(',').AppendNoAlloc(data.rot[3], 3).Append("]}");
    }

    public void LogGazeBegin(string object_id)
    {
        if(_loggingEnabled)
		{
			//Debug.Log("Gaze begin: " + object_id);
			
			SetGameState();
				
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.InspectObject, "gaze_object_begin");
            _ogdLog.EventParam("object_id", object_id);
            _ogdLog.SubmitEvent();
        }
    }

    public void LogGazeEnd(string object_id)
    {
        if(_loggingEnabled)
		{
			//Debug.Log("Gaze end: " + object_id);
			
			SetGameState();
			
            _ogdLog.BeginEvent(OGD.OGDEvents.PlayerAction.PointAndClick.InspectObject, "gaze_object_end");
            _ogdLog.EventParam("object_id", object_id);
            _ogdLog.SubmitEvent();

        }
    }

    static private unsafe string GenerateHardwareId() {
        using (SHA256 sha = SHA256.Create()) {
            byte[] nameData = sha.ComputeHash(Encoding.UTF8.GetBytes(_DB_NAME));
            byte[] hashData = sha.ComputeHash(Encoding.UTF8.GetBytes(SystemInfo.deviceUniqueIdentifier));
            StringBuilder sb = new StringBuilder(64);
            for(int i = 0; i < hashData.Length; i++) {
                sb.Append((nameData[i] ^ hashData[i]).ToString("x2"));
            }
            return sb.ToString();
        }
    }

    #endregion // Logging
}

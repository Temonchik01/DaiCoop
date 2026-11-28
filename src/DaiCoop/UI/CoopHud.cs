using System;
using DaiCoop.Core;
using Steamworks;
using UnityEngine;

namespace DaiCoop.UI;

internal sealed class CoopHud
{
    private readonly CoopSession _session;
    public bool ShowHud { get; set; } = true;

    public CoopHud(CoopSession session)
    {
        _session = session;
    }

    public void Draw(bool pendingRemoteDeath, float partnerDeathAt, int partnerHealth, bool partnerDead)
    {
        if (pendingRemoteDeath && _session.LocalSceneLoaded && _session.SessionScene == _session.CurrentSceneName)
        {
            float remaining = Math.Max(0f, partnerDeathAt - Time.realtimeSinceStartup);
            var box = new Rect(Screen.width * 0.5f - 250f, Screen.height * 0.5f - 70f, 500f, 140f);
            GUI.Box(box, "");
            var messageStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 30,
                fontStyle = FontStyle.Bold
            };
            messageStyle.normal.textColor = Color.red;
            GUI.Label(new Rect(box.x, box.y + 25f, box.width, 50f), "НАПАРНИК ПОМЕР", messageStyle);
            messageStyle.fontSize = 18;
            messageStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(box.x, box.y + 80f, box.width, 30f), $"Ви загинете через {remaining:0.0} с", messageStyle);
        }

        if (!ShowHud) return;

        GUI.skin.label.fontSize = 13;
        GUI.skin.label.normal.textColor = Color.white;

        GUI.Box(new Rect(14, 14, 340, 128), $"DaiCoop v{Plugin.Version} (F10 - приховати)");
        GUI.Label(new Rect(24, 38, 320, 22), $"Статус: {_session.StatusText}");

        if (_session.CurrentLobby != CSteamID.Nil)
        {
            GUI.Label(new Rect(24, 60, 320, 22), $"Лобі ID: {_session.CurrentLobby.m_SteamID}");
            string partnerInfo = _session.PartnerSteamId != CSteamID.Nil ? $"{_session.PartnerName} (підключено)" : "Очікування напарника...";
            GUI.Label(new Rect(24, 82, 320, 22), $"Напарник: {partnerInfo}");
            if (partnerHealth >= 0)
                GUI.Label(new Rect(24, 104, 320, 22), partnerDead ? "Напарник: загинув" : $"Здоров'я напарника: {partnerHealth}");
        }
        else
        {
            GUI.Label(new Rect(24, 60, 320, 22), "F1: Створити лобі | F2: Знайти лобі");
            GUI.Label(new Rect(24, 82, 320, 22), "F5: Вхід по ID з буфера | F4: Тест моделі");
        }
    }
}

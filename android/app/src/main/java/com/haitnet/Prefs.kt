package com.haitnet

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

data class Account(val username: String, val password: String, val operator: Int) {
    fun label() = "$username · " + when (operator) {
        1 -> "中国移动"
        2 -> "中国联通"
        3 -> "中国电信"
        else -> "本地账号"
    }
}

data class AccountSettings(val accounts: List<Account>, val selected: Int) {
    val active: Account? get() = accounts.getOrNull(selected)
}

class Prefs(context: Context) {
    private val sp = context.applicationContext.getSharedPreferences("haitnet", Context.MODE_PRIVATE)

    val ssidPrefix: String
        get() {
            val current = sp.getString("ssid", CampusWifi.DEFAULT_PREFIX).orEmpty().ifBlank { CampusWifi.DEFAULT_PREFIX }
            if (sp.contains("prefixes")) return current
            return sp.getString("target", "").orEmpty().takeIf { it in CampusWifi.PREFERRED } ?: current
        }

    val target: String get() = CampusWifi.explicitTarget(ssidPrefix)

    fun prefixes(): List<String> {
        val saved = runCatching { JSONArray(sp.getString("prefixes", "[]")) }.getOrElse { JSONArray() }
        return (CampusWifi.PREFERRED + ssidPrefix + List(saved.length()) { saved.optString(it) })
            .filter { it.isNotBlank() }.distinctBy { it.lowercase(java.util.Locale.ROOT) }
    }

    fun selectPrefix(prefix: String) {
        val updated = (prefixes() + prefix).distinctBy { it.lowercase(java.util.Locale.ROOT) }
        check(sp.edit().putString("ssid", prefix).putString("prefixes", JSONArray(updated).toString())
            .remove("target").commit())
    }

    val autoLogin: Boolean get() = sp.getBoolean("auto_login", true)

    var serviceEnabled: Boolean
        get() = sp.getBoolean("service_enabled", false)
        set(value) = sp.edit().putBoolean("service_enabled", value).apply()

    fun stopGuard() {
        sp.edit().putBoolean("service_enabled", false).commit()
    }

    fun accounts(): AccountSettings {
        val values = sp.all
        val stored = values["accounts"] as? String
        if (stored == null) {
            val user = values["username"] as? String ?: ""
            if (user.isEmpty()) return AccountSettings(emptyList(), -1)
            val encrypted = values["password"] as? String ?: ""
            val password = Crypto.decrypt(encrypted)
            check(encrypted.isEmpty() || password.isNotEmpty())
            return AccountSettings(listOf(Account(user, password, values["operator"] as? Int ?: 1)), 0)
        }
        val json = JSONArray(Crypto.decrypt(stored))
        val accounts = List(json.length()) { index ->
            val account = json.getJSONObject(index)
            Account(account.getString("user"), account.getString("password"), account.getInt("operator"))
        }
        val selected = (values["selected"] as? Int ?: 0).takeIf { it in accounts.indices }
        return AccountSettings(accounts, selected ?: if (accounts.isEmpty()) -1 else 0)
    }

    fun save(settings: AccountSettings, prefix: String = ssidPrefix, auto: Boolean = autoLogin) {
        accounts()
        val json = JSONArray()
        settings.accounts.forEach { account ->
            json.put(JSONObject().put("user", account.username).put("password", account.password)
                .put("operator", account.operator))
        }
        val encrypted = Crypto.encrypt(json.toString())
        check(encrypted.isNotEmpty())
        val updated = (prefixes() + prefix).distinctBy { it.lowercase(java.util.Locale.ROOT) }
        check(sp.edit().putString("accounts", encrypted).putInt("selected", settings.selected)
            .putString("ssid", prefix).putString("prefixes", JSONArray(updated).toString())
            .remove("target").putBoolean("auto_login", auto)
            .remove("username").remove("password").remove("operator").commit())
    }
}

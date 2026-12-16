package com.glasslink.app.net

import android.content.Context
import java.util.UUID

object DeviceIdentity {
    const val TYPE_PHONE = "phone"

    private const val PREFS = "glasslink"
    private const val KEY = "device_id"

    var id: String = newId()
        private set

    fun newId(): String = "GL-ANDROID-" + UUID.randomUUID().toString().replace("-", "").take(8).uppercase()

    fun restore(saved: String?) {
        if (!saved.isNullOrBlank()) {
            id = saved
        }
    }

    fun load(context: Context) {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val saved = prefs.getString(KEY, null)
        if (saved.isNullOrBlank()) {
            prefs.edit().putString(KEY, id).apply()
        } else {
            id = saved
        }
    }
}

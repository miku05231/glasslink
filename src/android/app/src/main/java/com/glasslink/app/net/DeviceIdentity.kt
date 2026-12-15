package com.glasslink.app.net

import java.util.UUID

object DeviceIdentity {
    const val TYPE_PHONE = "phone"

    var id: String = "GL-ANDROID-" + UUID.randomUUID().toString().take(8).uppercase()
        private set

    fun restore(saved: String?) {
        if (!saved.isNullOrBlank()) {
            id = saved
        }
    }
}

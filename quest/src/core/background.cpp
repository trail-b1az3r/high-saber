#include "core/background.hpp"

#include <sched.h>
#include <sys/resource.h>
#include <sys/syscall.h>
#include <unistd.h>

#include <thread>

namespace HighSaber {
    void StepBack() {
        // As Android's own background work, on any core. What a headset refuses of this stays as it was
        sched_param const none{};
        sched_setscheduler(0, SCHED_OTHER, &none);
        cpu_set_t cores;
        CPU_ZERO(&cores);
        for (int core = 0; core < CPU_SETSIZE; core++) CPU_SET(core, &cores);
        sched_setaffinity(0, sizeof(cores), &cores);
        setpriority(PRIO_PROCESS, static_cast<id_t>(syscall(SYS_gettid)), 10);
    }

    void InBackground(std::function<void()> work) {
        std::thread([work = std::move(work)] {
            StepBack();
            work();
        }).detach();
    }
}

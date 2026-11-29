using System;
using System.Collections.Generic;
using System.Threading;

namespace Fantasy
{
    public sealed class TimerScheduler
    {
        private long _idGenerator;
        private readonly List<(long Id, long DueTime, long Interval, Action Callback)> _timers = new();
        
        /// <summary>计时器数量（Inspector 显示用）。</summary>
        public int Count => _timers.Count;

        /// <summary>
        /// 创建一个只执行一次的计时器，返回计时器的 ID。
        /// </summary>
        public long OnceTimer(long time, Action action)
        {
            return Add(time, 0, action);
        }

        /// <summary>
        /// 创建一个重复执行的计时器，返回计时器的 ID。
        /// </summary>
        public long RepeatedTimer(long time, Action action)
        {
            if (time <= 0)
            {
                throw new ArgumentException($"time too small: {time}");
            }

            return Add(time, time, action);
        }

        public bool Remove(long timerId)
        {
            for (var i = 0; i < _timers.Count; i++)
            {
                if (_timers[i].Id == timerId)
                {
                    _timers.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 执行已经到期的计时器，返回距离下一个到期还有多少毫秒；没有计时器时返回 Timeout.Infinite。
        /// </summary>
        public int Update()
        {
            if (_timers.Count == 0)
            {
                return Timeout.Infinite;
            }

            // 单调时钟：不受系统时间被修改的影响。
            var now = Helper.TimeHelper.TickCount64;

            // 回调里可以增删计时器。删除会让后面的计时器前移，这一轮可能漏掉一个已到期的；
            // 它会让下面算出的等待时间为 0，循环马上再调用一次 Update 把它执行掉。
            for (var i = 0; i < _timers.Count; i++)
            {
                var timer = _timers[i];

                if (timer.DueTime > now)
                {
                    continue;
                }

                if (timer.Interval > 0)
                {
                    _timers[i] = (timer.Id, now + timer.Interval, timer.Interval, timer.Callback);
                }
                else
                {
                    _timers.RemoveAt(i--);
                }

                try
                {
                    timer.Callback();
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }

            if (_timers.Count == 0)
            {
                return Timeout.Infinite;
            }

            var next = long.MaxValue;

            foreach (var timer in _timers)
            {
                next = Math.Min(next, timer.DueTime);
            }

            return (int)Math.Clamp(next - Fantasy.Helper.TimeHelper.TickCount64, 0, int.MaxValue);
        }

        private long Add(long time, long interval, Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }
            
            var id = ++_idGenerator;
            _timers.Add((id, Fantasy.Helper.TimeHelper.TickCount64 + Math.Max(time, 0), interval, action));
            return id;
        }
    }
}

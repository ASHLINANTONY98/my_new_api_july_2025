-- ============================================================================
-- CRF: Upgrade Disciplinary Updation of Resign/Long/Sus Employees to MVC
-- proc_hrm_disciplinary_action_update stays AS IT IS (flags 1, 2, 3).
-- Only a new branch is added in each of the two existing procs.
-- p_pageval = <inner flag> | <inner indata>      (the "|" splitter, e.g.  1|21857   or   2|21857~NAME~...)
-- ============================================================================

-- 1) in proc_mod_hrms_get  (inner flags 1 = employee details, 3 = page access)
ELSIF p_flag = 'DISC_UPDATE_GET' THEN
  v_spliter_a := splitstr(p_pageval, '|');
  proc_hrm_disciplinary_action_update(
     p_flag         => TO_NUMBER(v_spliter_a(1)),
     p_indata       => v_spliter_a(2),
     p_as_outresult => p_as_outresult,
     p_errorstat    => errorStat,
     p_errormsg     => errorMsg);

-- 2) in proc_mod_hrms_post  (inner flag 2 = insert)
ELSIF p_flag = 'DISC_UPDATE_POST' THEN
  v_spliter_a := splitstr(p_pageval, '|');
  proc_hrm_disciplinary_action_update(
     p_flag         => TO_NUMBER(v_spliter_a(1)),
     p_indata       => v_spliter_a(2),
     p_as_outresult => p_as_outresult,
     p_errorstat    => errorStat,
     p_errormsg     => errorMsg);

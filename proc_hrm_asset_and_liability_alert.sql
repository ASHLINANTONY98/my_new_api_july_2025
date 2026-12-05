-- proc_hrm_asset_and_liability_alert  -  your morning proc with ONE change (marked  <<< CHANGED  below)
--
-- The two "annual" subqueries joined the person rows (DETAILS) to the declaration header by EMPLOYEE CODE, so a person
-- row of an OLDER year that was never finished (status 2 without a debt row) was matched with this year's header and
-- could block an employee who had already finished this year. They now join by the header sequence
-- (DETAILS.SEQ_ID = HEADER.SEQ_ID), so only the persons of this financial year's declaration are looked at.
--
-- SECOND CHANGE (completed = all persons done AND the final declaration submitted):
-- an employee whose declaration of this financial year is started but not submitted (DECLARATION_DATE is null)
-- is now blocked too, in the annual part and in the "joined in the last 30 days" part. Before, only the person
-- status was looked at (status 3 = completed), so someone who finished the persons but never submitted the final
-- declaration / Annexure-II was never blocked.
--
-- The "manager alert" part is unchanged: they only concern new joiners, who
-- have a single declaration, so older years cannot get mixed in.

create or replace procedure proc_hrm_asset_and_liability_alert is

v_curyear date;

begin
  
    
 select t.fiscal_year  into v_curyear from fiscal_year_vw t ;



---------------after one year----------------------------------------

insert into mana0809.EMPLOYEE_BLOCK_DTL(emp_code,block_id,block_date,block_status)
             
 select distinct x.emp_code,x.some_constant,x.current_date,x.another_constant from ( SELECT DISTINCT e.emp_code,
                9997 AS some_constant,
                SYSDATE AS current_date,
                1 AS another_constant
  FROM mana0809.employee_master e
 WHERE e.status_id = 1
    and e.emp_type in(1,2)
    and e.emp_code   in
                   (select c.emp_code from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c 
                   left join mana0809.TBL_HRM_ASSET_AND_LIABILITY t on(c.seq_id=t.seq_id)   -- <<< CHANGED (was c.emp_code=t.emp_code)
                   where c.status =2
                   and c.spouse_and_depen_name <> 'nill' 
                and not exists ( select * from TBL_HRM_DEBT_LIABILITY g where g.seq_id=c.sequence )
                 --AND EXTRACT(YEAR FROM t.enter_date) = EXTRACT(YEAR FROM  v_curyear) 
                 AND t.enter_date >= v_curyear 
                 )
    and to_date(sysdate)-to_date(e.join_dt)>30
    
    union all
     SELECT DISTINCT e.emp_code,
                9997 AS some_constant,
                SYSDATE AS current_date,
                1 AS another_constant
  FROM mana0809.employee_master e
 WHERE e.status_id = 1
    and e.emp_type in(1,2)
    and e.emp_code not  in
                   (select c.emp_code from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c 
                   left join mana0809.TBL_HRM_ASSET_AND_LIABILITY t on(c.seq_id=t.seq_id)   -- <<< CHANGED (was c.emp_code=t.emp_code)
                   where c.status in (0,1,2,3)
                    --AND EXTRACT(YEAR FROM t.enter_date) = EXTRACT(YEAR FROM  v_curyear) 
                    AND t.enter_date >= v_curyear 
                 )
    and to_date(sysdate)-to_date(e.join_dt)>30

    union all
     -- NEW: started this financial year but the final declaration is not submitted
     SELECT DISTINCT e.emp_code,
                9997 AS some_constant,
                SYSDATE AS current_date,
                1 AS another_constant
  FROM mana0809.employee_master e
 WHERE e.status_id = 1
    and e.emp_type in(1,2)
    and e.emp_code in
                   (select x1.emp_code
                       from (select t.emp_code,
                                    t.declaration_date,
                                    row_number() over (partition by t.emp_code order by t.enter_date desc, t.seq_id desc) rn
                               from mana0809.TBL_HRM_ASSET_AND_LIABILITY t
                              where t.enter_date >= v_curyear) x1
                      where x1.rn = 1
                        and x1.declaration_date is null)
    and to_date(sysdate)-to_date(e.join_dt)>30)x ;


 --------------------all joing after 15 days live employees-------------------------------
 
 insert into mana0809.EMPLOYEE_BLOCK_DTL(emp_code,block_id,block_date,block_status)

   
                      SELECT DISTINCT x.emp_code,
                9997,
                SYSDATE,
               1
  FROM 
 ( select e.emp_code, e.join_dt
        from mana0809.employee_master e
      
       where e.status_id = 1
         and e.emp_type in (1, 2)
         and to_date(sysdate) - to_date(e.join_dt) <= 30
            
         and e.emp_code in
             (select c.emp_code
                from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c
               where c.status = 2
                 and c.spouse_and_depen_name <> 'nill'
                 and not exists (select *
                        from TBL_HRM_DEBT_LIABILITY g
                       where g.seq_id = c.sequence))
      union all
      
      select e.emp_code, e.join_dt
        from mana0809.employee_master e
      
       where e.status_id = 1
         and e.emp_type in (1, 2)
         and to_date(sysdate) - to_date(e.join_dt) <= 30
            
         and not exists (select *
                from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c
               where e.emp_code = c.emp_code
                 and c.status in (0))
      
      union all
      
      select d.emp_code, d.join_dt
      
        from employee_master d, mana0809.TBL_EMP_STAFFWELFARE_DATA_ALL d1
      
       where d.emp_code = d1.emp_code
        and d.emp_type in (1, 2)
         and d.emp_code in (select c.emp_code
                              from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c
                             where c.status = 1
                            
                            )
            
         and d.status_id = 1
         and to_date(sysdate) - to_date(d.join_dt) <= 30
      
      union all
      
      select d.emp_code, d.join_dt
        from employee_master                        d,
             mana0809.TBL_EMP_STAFFWELFARE_DATA_ALL d1,
             TBL_HRM_ASSET_AND_LIABILITY_DETAILS    k
      
       where d.emp_code = d1.emp_code
        and d.emp_type in (1, 2)
         and k.emp_code = d.emp_code
         and k.sequence not in
             (select m.seq_id from TBL_HRM_MOVABLE_FORMS m)
            
         and d.status_id = 1
         and k.status = 0
         and k.spouse_and_depen_name <> 'nill'
         and to_date(sysdate) - to_date(d.join_dt) <= 30

      union all

      -- NEW: started this financial year but the final declaration is not submitted
      select e.emp_code, e.join_dt
        from mana0809.employee_master e
       where e.status_id = 1
         and e.emp_type in (1, 2)
         and to_date(sysdate) - to_date(e.join_dt) <= 30
         and e.emp_code in
                   (select x1.emp_code
                       from (select t.emp_code,
                                    t.declaration_date,
                                    row_number() over (partition by t.emp_code order by t.enter_date desc, t.seq_id desc) rn
                               from mana0809.TBL_HRM_ASSET_AND_LIABILITY t
                              where t.enter_date >= v_curyear) x1
                      where x1.rn = 1
                        and x1.declaration_date is null)

          )x;
 -------hod alter---------------------------

  insert into mana0809.EMPLOYEE_BLOCK_DTL(emp_code,block_id,block_date,block_status)

    
     SELECT DISTINCT x.direct_manager,
                9997,
                SYSDATE,
                1
                 from ( select d1.direct_manager
          from employee_master d, mana0809.TBL_EMP_STAFFWELFARE_DATA_ALL d1
         where d.emp_code = d1.emp_code
           and d.emp_type in (1, 2)   
           and d.emp_code in
               (select c.emp_code
                  from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c
                 where c.status = 2
                   and c.spouse_and_depen_name <> 'nill'
                   and not exists (select *
                          from TBL_HRM_DEBT_LIABILITY g
                         where g.seq_id = c.sequence))
              
          --and d1.direct_manager = headcode
           and d.status_id = 1
           and to_date(sysdate) - to_date(d.join_dt) > 15
           and to_date(sysdate) - to_date(d.join_dt) <= 30
        
        union all
select d1.direct_manager
          from employee_master d, mana0809.TBL_EMP_STAFFWELFARE_DATA_ALL d1
         where d.emp_code = d1.emp_code
         and d.emp_type in (1, 2)
         and not exists (select d.emp_code
                  from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c
                 where d.emp_code=c.emp_code
               and c.status in (0)
                 )
      -- and d1.direct_manager = headcode
       and d.status_id = 1
       
       --and v.spouse_and_depen_name <>'nill'
       and to_date(sysdate) - to_date(d.join_dt) > 15
        and to_date(sysdate) - to_date(d.join_dt) <= 30
       
        union all
       
        select d1.direct_manager

          from employee_master d, mana0809.TBL_EMP_STAFFWELFARE_DATA_ALL d1
        
         where d.emp_code = d1.emp_code
         and d.emp_type in (1, 2)
        and d.emp_code  in
               (select c.emp_code
                  from TBL_HRM_ASSET_AND_LIABILITY_DETAILS c
                 where c.status = 1
                
                   )
      
       and d.status_id = 1
       and to_date(sysdate) - to_date(d.join_dt) > 15
        and to_date(sysdate) - to_date(d.join_dt) <= 30
       
       
        union all
        
        select d1.direct_manager
          from employee_master d, mana0809.TBL_EMP_STAFFWELFARE_DATA_ALL d1,TBL_HRM_ASSET_AND_LIABILITY_DETAILS k
        
         where d.emp_code = d1.emp_code
         and d.emp_type in (1, 2)
         and k.emp_code=d.emp_code
        and k.sequence not  in
               (select m.seq_id
                  from TBL_HRM_MOVABLE_FORMS m
                )
     
       and d.status_id = 1
       and k.status=0
      and  k.spouse_and_depen_name <>'nill'
       and to_date(sysdate) - to_date(d.join_dt) > 15
        and to_date(sysdate) - to_date(d.join_dt) <= 30
        )x;
            
------------------------------------------------------------------
 commit;
end proc_hrm_asset_and_liability_alert;
/
